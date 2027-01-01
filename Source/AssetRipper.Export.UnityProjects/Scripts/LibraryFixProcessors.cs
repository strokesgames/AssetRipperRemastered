using AssetRipper.Export.Configuration;
using AssetRipper.Processing;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// The processors that change the assemblies of a game so that Unity and the C# compiler accept them as libraries.
/// </summary>
internal static class LibraryFixProcessors
{
	/// <summary>
	/// The ones that need the recovered code. They run after those of <see cref="SourceFixProcessors.AfterRecovery"/>.
	/// </summary>
	public static IEnumerable<IAssetProcessor> AfterRecovery(FullConfiguration settings)
	{
		return [new ClassLibraryKeyProcessor(), new InModifierProcessor(), new ObjectAttributeValueProcessor()];
	}
}
