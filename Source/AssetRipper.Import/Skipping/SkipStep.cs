namespace AssetRipper.Import.Skipping;

/// <summary>
/// Describes a step that is left out for the things it cannot handle, in words for the log and the web page.
/// </summary>
/// <param name="Problem">What could not be done with the thing, such as "could not be read".</param>
/// <param name="Result">What that means for the export, as a sentence such as "It is not exported.".</param>
public readonly record struct SkipStep(string Problem, string Result);
