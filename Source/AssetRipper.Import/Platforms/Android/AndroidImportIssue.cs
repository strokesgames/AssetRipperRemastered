namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// One problem found while validating an APK or OBB file.
/// </summary>
/// <param name="Code">What the problem is.</param>
/// <param name="Severity">Whether the problem blocks loading.</param>
/// <param name="Arguments">Values for the message, as documented on each <see cref="AndroidImportIssueCode"/>.</param>
public sealed record AndroidImportIssue(AndroidImportIssueCode Code, AndroidImportSeverity Severity, IReadOnlyList<string> Arguments);
