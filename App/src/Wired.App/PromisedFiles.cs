using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>
/// Files of a server dragged out of the program. The Explorer gets files that are not there yet: each is fetched when it reads it,
/// among the transfers, then handed over. Windows has no such thing for a folder: those are not offered.
/// </summary>
internal static class PromisedFiles
{
    public static void Offer(DataPackage data, FilesModel files, IReadOnlyList<FileModel> held)
    {
        FileModel[] offered = [.. held.Where(file => !file.IsFolder && file.CanDownload)];
        // Half of what is held would be worse than nothing: one would think that all of it is there.
        if (offered.Length == 0 || offered.Length < held.Count) return;
        var queue = DispatcherQueue.GetForCurrentThread();
        data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var waiting = request.GetDeferral();
            try
            {
                List<IStorageItem> made = [];
                foreach (var file in offered) made.Add(await Promise(Usable(file.Name), (folder, then) => queue.Later(() => files.Fetch(file, folder, then), "a file dragged out")));
                request.SetData(made);
            }
#pragma warning disable CA1031 // It is Windows that calls: an error would go to nobody. Nothing is given, and it is noted.
            catch (Exception error) { Trouble.Fault(error, "files dragged out"); }
#pragma warning restore CA1031
            finally { waiting.Complete(); }
        });
    }

    /// <summary>The name comes from the network.</summary>
    internal static string Usable(string name)
    {
        var made = string.Concat(name.Select(letter => letter < ' ' || "\\/:*?\"<>|".Contains(letter, StringComparison.Ordinal) ? '_' : letter)).TrimEnd('.', ' ');
        return made.Length == 0 ? "_" : made.Length > 200 ? made[..150] + Path.GetExtension(made) : made;
    }

    /// <param name="fetch">Puts the file in the folder, then says where, or null.</param>
    internal static async Task<IStorageItem> Promise(string name, Action<string, Action<string?>> fetch) => await StorageFile.CreateStreamedFileAsync(name, stream =>
    {
        var folder = Directory.CreateTempSubdirectory("Wired-out-").FullName;
        fetch(folder, path => Task.Run(() =>
        {
            try
            {
                if (path is null) { stream.FailAndClose(StreamedFileFailureMode.Incomplete); return; }
                using (stream)
                using (var output = stream.AsStreamForWrite())
                using (var input = File.OpenRead(path)) input.CopyTo(output);
            }
#pragma warning disable CA1031 // The Explorer may have given up, or the disk be full: it says so itself.
            catch (Exception error) { Trouble.Step($"a file handed over: {error.GetType().Name}"); }
#pragma warning restore CA1031
            finally { try { Directory.Delete(folder, recursive: true); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } }
        }));
    }, null);
}
