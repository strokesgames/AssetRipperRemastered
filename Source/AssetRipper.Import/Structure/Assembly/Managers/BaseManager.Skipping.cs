using AsmResolver.DotNet;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.IO.Files;
using AssetRipper.SerializationLogic;

namespace AssetRipper.Import.Structure.Assembly.Managers;

public partial class BaseManager
{
	private static SkipStep LoadingAssembly { get; } = new("could not be loaded", "Its scripts are missing, and the fields of the assets that use them are empty.");
	private static SkipStep ReadingType { get; } = new("could not be read", "The fields of the assets that use it are empty.");

	/// <summary>
	/// The types that could not be read, and why.
	/// </summary>
	private readonly Dictionary<TypeDefinition, string> unreadableTypes = new();

	/// <summary>
	/// Receives the assemblies and types that could not be read.
	/// </summary>
	public SkipReport Skipped { get; internal set; } = new(LogCategory.Import);

	/// <summary>
	/// Loads an assembly, so that a damaged one does not take the scripts of all the others.
	/// </summary>
	/// <param name="filePath">The assembly file.</param>
	/// <param name="fileSystem">The file system that holds it.</param>
	/// <returns>The assembly, or null if it cannot be loaded. It counts as missing then, so nothing tries to load it again.</returns>
	protected AssemblyDefinition? TryLoadAssembly(string filePath, FileSystem fileSystem)
	{
		string name = Path.GetFileNameWithoutExtension(filePath);
		bool hadAssembly = m_assemblies.ContainsKey(name);
		try
		{
			return Load(filePath, fileSystem);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			if (!hadAssembly)
			{
				m_assemblies[name] = null;
			}
			Skipped.Add(new SkippedItem($"Assembly '{name}'", null, LoadingAssembly, ex.Message), ex);
			return null;
		}
	}

	/// <summary>
	/// Reads the fields of a type. A type whose metadata is damaged is not serializable.
	/// </summary>
	/// <remarks>
	/// The cache holds types whose fields are not complete yet, so it is cleared when reading one ends early.
	/// Otherwise the incomplete type would be used for the next asset, whose data would be misread.
	/// </remarks>
	private bool TryCreateSerializableType(
		FieldSerializer fieldSerializer,
		TypeDefinition type,
		Dictionary<ITypeDefOrRef, SerializableType> typeCache,
		[NotNullWhen(true)] out SerializableType? result,
		[NotNullWhen(false)] out string? failureReason)
	{
		if (unreadableTypes.TryGetValue(type, out failureReason))
		{
			result = null;
			return false;
		}
		try
		{
			return fieldSerializer.TryCreateSerializableType(type, typeCache, out result, out failureReason);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			typeCache.Clear();
			unreadableTypes.Add(type, ex.Message);
			Skipped.Add(type, ReadingType, ex);
			result = null;
			failureReason = ex.Message;
			return false;
		}
	}
}
