#!/usr/bin/env python3
"""Writes the Swift and C# types of the contract. --check: only says whether they are up to date.
--kotlin <file>: the Kotlin types, for Android, at that place and nothing else."""
import json, re, sys
from pathlib import Path

root = Path(__file__).resolve().parent.parent
contract = json.loads((root / "Contract/contract.json").read_text())
SWIFT = {"string": "String", "bool": "Bool", "uint32": "UInt32", "uint64": "UInt64", "int64": "Int64", "double": "Double", "data": "Data"}
CSHARP = {"string": "string", "bool": "bool", "uint32": "uint", "uint64": "ulong", "int64": "long", "double": "double", "data": "byte[]"}


KOTLIN = {"string": "String", "bool": "Boolean", "uint32": "UInt", "uint64": "ULong", "int64": "Long", "double": "Double", "data": "Bytes"}


def pascal(name): return "".join(p[0].upper() + p[1:] for p in name.split("."))
def camel(name): return pascal(name)[0].lower() + pascal(name)[1:]
def fields(spec): return [(k.rstrip("?"), v, k.endswith("?")) for k, v in spec.items()]


def mapped(kind, table, array, prefix=""):
    known = set(contract["types"]) | set(table)
    inner = kind.strip("[]")
    if inner not in known: sys.exit(f"unknown type {kind}")
    name = table.get(inner, prefix + inner)
    return array.format(name) if kind.startswith("[") else name


def swift():
    out = ["// Generated from Contract/contract.json by Contract/generate.py. Do not edit.", "", "import Foundation", ""]
    def struct(name, spec, conformance, extra=()):
        out.append(f"struct {name}: {conformance} {{")
        out.extend("    " + line for line in extra)
        for field, kind, optional in fields(spec):
            out.append(f"    var {field}: {mapped(kind, SWIFT, '[{}]', 'Wire')}{'?' if optional else ''}")
        out.extend(["}", ""])
    for name, spec in contract["types"].items():
        struct("Wire" + name, spec, "Codable, Equatable")
    out.append("protocol BridgeEvent: Encodable { static var name: String { get } }\n")
    for name, spec in contract["events"].items():
        struct(pascal(name) + "Event", spec,
               "BridgeEvent, Decodable, Equatable", [f'static let name = "{name}"'])
    for name, spec in contract["commands"].items():
        struct(pascal(name) + "Command", spec, "Codable, Equatable")
    out.append("enum BridgeCommand: Equatable {")
    for name in contract["commands"]:
        p = pascal(name); out.append(f"    case {p[0].lower() + p[1:]}({p}Command)")
    out.extend(["", "    /// nil for a name this version does not know.", "    init?(name: String, json: Data) throws {",
                "        let decoder = JSONDecoder()", "        switch name {"])
    for name in contract["commands"]:
        p = pascal(name); out.append(f'        case "{name}": self = .{p[0].lower() + p[1:]}(try decoder.decode({p}Command.self, from: json))')
    out.extend(["        default: return nil", "        }", "    }", "}", ""])
    out.extend(["/// What is asked with wired_ask, and answered at once.", "enum BridgeQuestion {"])
    for name, (asked, _) in contract["questions"].items(): out.append(f"    case {camel(name)}(Wire{asked})")
    out.extend(["", "    /// nil for a name this version does not know.", "    init?(name: String, json: Data) throws {",
                "        let decoder = JSONDecoder()", "        switch name {"])
    for name, (asked, _) in contract["questions"].items(): out.append(f'        case "{name}": self = .{camel(name)}(try decoder.decode(Wire{asked}.self, from: json))')
    out.extend(["        default: return nil", "        }", "    }", "}", ""])
    return "\n".join(out)


def csharp():
    out = ["// Generated from Contract/contract.json by Contract/generate.py. Do not edit.", "#nullable enable", "",
           "using System.Collections.Generic;", "using System.Text.Json;", "using System.Text.Json.Serialization;", "",
           "namespace Wired.Bridge;", ""]
    def record(name, spec, base=""):
        params = []
        for field, kind, optional in sorted(fields(spec), key=lambda f: f[2]):
            params.append(f"{mapped(kind, CSHARP, 'IReadOnlyList<{}>')}{'?' if optional else ''} {pascal(field)}{' = null' if optional else ''}")
        out.extend([f"public sealed record {name}({', '.join(params)}){base};", ""])
    for name, spec in contract["types"].items(): record(name, spec)
    out.extend(["/// <summary>Something the bridge tells. Session is 0 for what concerns none.</summary>",
                "public abstract record BridgeEvent { [JsonIgnore] public ulong Session { get; init; } }", ""])
    for name, spec in contract["events"].items(): record(pascal(name) + "Event", spec, " : BridgeEvent")
    out.extend(["/// <summary>Something asked of a session.</summary>", "public abstract record BridgeCommand { [JsonIgnore] public abstract string CommandName { get; } }", ""])
    for name, spec in contract["commands"].items():
        record(pascal(name) + "Command", spec, " : BridgeCommand")
        out[-2] = out[-2][:-1] + f' {{ [JsonIgnore] public override string CommandName => "{name}"; }}'
    out.extend(["[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,",
                "    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]"])
    names = list(contract["types"]) + [pascal(n) + "Event" for n in contract["events"]] + [pascal(n) + "Command" for n in contract["commands"]]
    out.extend(f"[JsonSerializable(typeof({n}))]" for n in names)
    out.extend(["internal sealed partial class ContractJson : JsonSerializerContext;", "", "public static class Contract", "{",
                "    /// <summary>Null for an event this version does not know: a newer bridge may send some.</summary>",
                "    /// <exception cref=\"JsonException\">The content is not the one of the contract.</exception>",
                "    public static BridgeEvent? Decode(string name, System.ReadOnlySpan<byte> json) => name switch", "    {"])
    for name in contract["events"]: out.append(f'        "{name}" => JsonSerializer.Deserialize(json, ContractJson.Default.{pascal(name)}Event),')
    out.extend(["        _ => null,", "    };", "", "    public static byte[] Encode(BridgeCommand command) => command switch", "    {"])
    for name in contract["commands"]: out.append(f"        {pascal(name)}Command c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.{pascal(name)}Command),")
    out.extend(['        _ => throw new System.ArgumentOutOfRangeException(nameof(command)),', "    };", "",
                "    public static byte[] Encode(SessionConfiguration configuration) =>",
                "        JsonSerializer.SerializeToUtf8Bytes(configuration, ContractJson.Default.SessionConfiguration);"])
    for name, (asked, answered) in contract["questions"].items():
        out.extend(["", f'    public const string {pascal(name)} = "{name}";', f"    public static byte[] Encode({asked} question) => JsonSerializer.SerializeToUtf8Bytes(question, ContractJson.Default.{asked});",
                    f"    public static {answered}? Decode{answered}(System.ReadOnlySpan<byte> json) => JsonSerializer.Deserialize(json, ContractJson.Default.{answered});"])
    out.extend(["}", ""])
    return "\n".join(out)


def kotlin():
    out = ["// Generated from Contract/contract.json by Contract/generate.py. Do not edit.", "",
           "package fr.readwrite.wired.bridge", "", "import kotlinx.serialization.Serializable", "import kotlinx.serialization.json.Json", ""]
    def record(name, spec, base="", body=()):
        params = [f"    val {field}: {mapped(kind, KOTLIN, 'List<{}>')}{'? = null' if optional else ''}," for field, kind, optional in fields(spec)]
        # A data class needs something to hold.
        out.append("@Serializable")
        out.extend([f"data class {name}(", *params, f"){base}" if not body else f"){base} {{"] if params else [f"data object {name}{base}" + (" {" if body else "")])
        out.extend("    " + line for line in body)
        if body: out.append("}")
        out.append("")
    for name, spec in contract["types"].items(): record(name, spec)
    out.extend(["/** Something the bridge tells. */", "sealed interface BridgeEvent", ""])
    for name, spec in contract["events"].items(): record(pascal(name) + "Event", spec, " : BridgeEvent")
    out.extend(["/** Something asked of a session. */", "sealed interface BridgeCommand {", "    val commandName: String", "}", ""])
    for name, spec in contract["commands"].items():
        record(pascal(name) + "Command", spec, " : BridgeCommand", [f'override val commandName get() = "{name}"'])
    out.extend(["object Contract {", "    private val json = Json { ignoreUnknownKeys = true; explicitNulls = false }", "",
                "    /** Null for an event this version does not know: a newer bridge may send some. Throws when the content is not the one of the contract. */",
                "    fun decode(name: String, content: String): BridgeEvent? = when (name) {"])
    for name in contract["events"]: out.append(f'        "{name}" -> json.decodeFromString<{pascal(name)}Event>(content)')
    out.extend(["        else -> null", "    }", "", "    fun encode(command: BridgeCommand): String = when (command) {"])
    for name in contract["commands"]: out.append(f"        is {pascal(name)}Command -> json.encodeToString(command)")
    out.extend(["    }", "", "    fun encode(configuration: SessionConfiguration): String = json.encodeToString(configuration)"])
    for name, (asked, answered) in contract["questions"].items():
        constant = name.replace(".", "_").upper()
        out.extend(["", f'    const val {constant} = "{name}"', f"    fun encode(question: {asked}): String = json.encodeToString(question)",
                    f"    fun decode{answered}(content: String): {answered} = json.decodeFromString(content)"])
    out.extend(["}", ""])
    return "\n".join(out)


targets = {root / "Bridge/Sources/WiredBridge/Contract.generated.swift": swift(), root / "App/src/Wired.Bridge/Contract.g.cs": csharp()}
if "--kotlin" in sys.argv: targets = {Path(sys.argv[sys.argv.index("--kotlin") + 1]).resolve(): kotlin()}
stale = [p for p, text in targets.items() if not p.exists() or p.read_text() != text]
if "--check" in sys.argv:
    for path in stale: print(f"not up to date: {path.name}")
    sys.exit(bool(stale))
for path in stale:
    path.parent.mkdir(parents=True, exist_ok=True); path.write_text(text := targets[path])
    print(f"wrote {path.name}, {len(text.splitlines())} lines")
