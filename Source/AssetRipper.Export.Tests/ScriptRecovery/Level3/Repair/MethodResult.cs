namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// What is known about one method after the repair.
/// </summary>
/// <param name="Assembly">The assembly.</param>
/// <param name="Method">The full name of the method in the export.</param>
/// <param name="OldName">The full name that it had before.</param>
/// <param name="Verdict">The verdict.</param>
/// <param name="Detail">Why, or null if the verdict says everything.</param>
internal sealed record MethodResult(string Assembly, string Method, string OldName, RepairVerdict Verdict, string? Detail);
