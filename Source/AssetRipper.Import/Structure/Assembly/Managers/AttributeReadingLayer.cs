using AssetRipper.Import.Logging;
using Cpp2IL.Core.Api;
using Cpp2IL.Core.Model.Contexts;

namespace AssetRipper.Import.Structure.Assembly.Managers;

/// <summary>
/// Reads the custom attributes of every member of an IL2CPP game, without analyzing native code.
/// </summary>
/// <remarks>
/// Before metadata version 29, attributes are created by native generator functions. Cpp2IL's own layer
/// analyzes those functions, does not use the result, and drops every attribute of a member whose function it cannot analyze,
/// <c>[SerializeField]</c> included. The attribute types are in the metadata, so this layer skips the analysis.
/// A member whose attributes cannot be read at all loses only its own attributes, not the scripts of the whole game.
/// Empty texts, which Cpp2IL reads as null, are restored by <see cref="EmptyAttributeTexts"/>.
/// </remarks>
public sealed class AttributeReadingLayer : Cpp2IlProcessingLayer
{
	public override string Name => nameof(AttributeReadingLayer);

	public override string Id => Name;

	public override void Process(ApplicationAnalysisContext appContext, Action<int, int>? progressCallback = null)
	{
		int failures = ReadAll(GetMembers(appContext), Read);
		if (failures > 0)
		{
			Logger.Warning(LogCategory.Import, $"The custom attributes of {failures} members could not be read. Private fields among them may be missing from exported assets.");
		}
	}

	/// <summary>
	/// Reads the attributes of every member, and goes on after one that fails.
	/// </summary>
	/// <param name="members">The members.</param>
	/// <param name="read">Reads the attributes of one member.</param>
	/// <returns>The number of members that failed. Only the first failure is logged in detail.</returns>
	public static int ReadAll<T>(IEnumerable<T> members, Action<T> read)
	{
		int failures = 0;
		foreach (T member in members)
		{
			try
			{
				read(member);
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				if (failures == 0)
				{
					Logger.Error(LogCategory.Import, $"The custom attributes of {member} could not be read.", ex);
				}
				failures++;
			}
		}
		return failures;
	}

	private static void Read(HasCustomAttributes member)
	{
		try
		{
			member.AnalyzeCustomAttributeData(false);
		}
		finally
		{
			// The attributes before one that cannot be read are kept.
			EmptyAttributeTexts.Restore(member);
		}
	}

	private static IEnumerable<HasCustomAttributes> GetMembers(ApplicationAnalysisContext appContext)
	{
		foreach (AssemblyAnalysisContext assembly in appContext.Assemblies)
		{
			yield return assembly;
			yield return assembly.ManifestModule;
		}
		foreach (TypeAnalysisContext type in appContext.AllTypes)
		{
			yield return type;
			foreach (EventAnalysisContext @event in type.Events)
			{
				yield return @event;
			}
			foreach (FieldAnalysisContext field in type.Fields)
			{
				yield return field;
			}
			foreach (MethodAnalysisContext method in type.Methods)
			{
				yield return method;
				foreach (ParameterAnalysisContext parameter in method.Parameters)
				{
					yield return parameter;
				}
			}
			foreach (PropertyAnalysisContext property in type.Properties)
			{
				yield return property;
			}
		}
	}
}
