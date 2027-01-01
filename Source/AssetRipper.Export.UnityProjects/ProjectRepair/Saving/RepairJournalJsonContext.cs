using System.Text.Json.Serialization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Saving;

/// <summary>
/// Writes and reads <see cref="RepairJournal"/> without reflection.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(RepairJournal))]
internal sealed partial class RepairJournalJsonContext : JsonSerializerContext;
