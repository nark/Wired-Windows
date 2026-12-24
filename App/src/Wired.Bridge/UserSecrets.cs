using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wired.Bridge;

/// <summary>Passwords, and the key of the messages left while away.</summary>
public interface ISecretStore
{
    /// <summary>Null when there is none, or when it cannot be opened (another account, another computer).</summary>
    byte[]? Read(string name);
    /// <summary>False when it could not be saved: it is then only remembered until the program ends.</summary>
    bool Write(string name, ReadOnlySpan<byte> secret);
    void Remove(string name);
}

/// <summary>A file of sealed secrets. The name of each is part of its seal: one cannot be put in the place of another.</summary>
public sealed class UserSecrets(string path, ISealer sealer) : ISecretStore
{
    private readonly Lock gate = new();
    /// <summary>What could not be sealed, or that the disk did not take.</summary>
    private readonly Dictionary<string, byte[]> unsaved = [];

    public byte[]? Read(string name)
    {
        lock (gate)
        {
            if (unsaved.TryGetValue(name, out var kept)) return [.. kept];
            return Load().TryGetValue(name, out var closed) ? sealer.Open(name, closed) : null;
        }
    }

    public bool Write(string name, ReadOnlySpan<byte> secret)
    {
        lock (gate)
        {
            try
            {
                if (sealer.Seal(name, secret) is { } closed)
                {
                    var all = Load();
                    all[name] = closed;
                    Save(all);
                    unsaved.Remove(name);
                    return true;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            unsaved[name] = secret.ToArray();
            return false;
        }
    }

    public void Remove(string name)
    {
        lock (gate)
        {
            unsaved.Remove(name);
            var all = Load();
            if (all.Remove(name)) Save(all);
        }
    }

    /// <summary>The key of the offline messages, made at the first call. Null when it could not be saved, or when the one that is there cannot be opened: it is not replaced.</summary>
    public byte[]? StorageKey()
    {
        const string name = "storage-key";
        lock (gate)
        {
            if (Load().ContainsKey(name)) return Read(name) is { Length: 32 } key ? key : null;
            var made = RandomNumberGenerator.GetBytes(32);
            if (Write(name, made)) return made;
            // Messages would be encrypted for keys that the next start could not open.
            unsaved.Remove(name);
            return null;
        }
    }

    private Dictionary<string, byte[]> Load()
    {
        if (!File.Exists(path)) return [];
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), SecretsJson.Default.DictionaryStringByteArray) ?? [];
        }
        catch (JsonException)
        {
            // Put aside rather than lost, and the program starts.
            File.Move(path, $"{path}.damaged-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", overwrite: true);
            return [];
        }
    }

    private void Save(Dictionary<string, byte[]> all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".new";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(all, SecretsJson.Default.DictionaryStringByteArray));
        File.Move(temporary, path, overwrite: true);
    }
}

[JsonSerializable(typeof(Dictionary<string, byte[]>))]
internal sealed partial class SecretsJson : JsonSerializerContext;
