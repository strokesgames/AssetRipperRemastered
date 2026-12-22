namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// Adds one kind of content to a model whose hierarchy is complete.
/// </summary>
/// <remarks>
/// A step catches what goes wrong with one character, reports it and goes on with the next one. An exception that leaves the
/// step costs the whole file its characters, see <see cref="CharacterModelExporter"/>.
/// </remarks>
internal interface ICharacterStep
{
	void AddTo(CharacterModel model);
}
