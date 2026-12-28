using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Smb2Godot;

/// <summary>
/// How everything saved or sent becomes text. iOS can't work this out while the
/// game runs, so it is made when the game is built.
/// </summary>
[JsonSerializable(typeof(Dictionary<string, int>))]
[JsonSerializable(typeof(Dictionary<string, object>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(Accounts.Session))]
[JsonSerializable(typeof(PackedFiles))]
[JsonSerializable(typeof(CustomLevel))]
[JsonSerializable(typeof(PackedGhost))]
internal sealed partial class SaveJson : JsonSerializerContext
{
}

internal sealed record PackedFiles([property: JsonPropertyName("format")] int Format, [property: JsonPropertyName("files")] SortedDictionary<string, string> Files);

internal sealed record PackedGhost([property: JsonPropertyName("format")] int Format, [property: JsonPropertyName("data")] string Data);
