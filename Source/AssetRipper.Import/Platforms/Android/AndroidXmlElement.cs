namespace AssetRipper.Import.Platforms.Android;

/// <summary>
/// An element read from Android binary XML, with its attributes but without its children.
/// </summary>
/// <param name="Name">The element name, or <see langword="null"/> when the string is missing.</param>
/// <param name="Attributes">The attributes in file order.</param>
public sealed record AndroidXmlElement(string? Name, IReadOnlyList<AndroidXmlAttribute> Attributes);
