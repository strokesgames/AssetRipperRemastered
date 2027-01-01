using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace AssetRipper.Import.Structure.Assembly;

public static partial class MonoScriptExtensions
{
	/// <summary>
	/// Gets the serialized fields of a script.
	/// </summary>
	/// <param name="monoScript">The script.</param>
	/// <param name="assemblyManager">The assemblies of the game.</param>
	/// <param name="failureReason">Why there are no fields, or null.</param>
	/// <returns>The fields, or null if the script is missing, has no serialized fields, or is in an assembly with damaged metadata.</returns>
	public static SerializableType? GetBehaviourType(this IMonoScript monoScript, IAssemblyManager assemblyManager, out string? failureReason)
	{
		try
		{
			return ReadBehaviourType(monoScript, assemblyManager, out failureReason);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			failureReason = $"Its assembly is damaged: {ex.Message}";
			return null;
		}
	}
}
