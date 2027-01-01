using AssetRipper.Assets;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Component;
using System.Text.Json;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// Writes the components of an object with all their fields.
/// </summary>
/// <remarks>
/// The fields of scripts are read into a private copy. Reading them the usual way puts them into the game, where a second request and an
/// export would meet them half finished.
/// </remarks>
/// <param name="writer">The answer.</param>
/// <param name="links">Writes the links.</param>
/// <param name="assemblyManager">The assemblies of the game, for the fields of scripts.</param>
internal sealed class ComponentDetailsWriter(Utf8JsonWriter writer, AssetLinks links, IAssemblyManager assemblyManager)
{
	/// <summary>
	/// Writes all components as a JSON array, in the order of the game.
	/// </summary>
	public void Write(IGameObject gameObject)
	{
		writer.WriteStartArray();
		foreach (IPPtr_Component pointer in gameObject.FetchComponents())
		{
			IUnityObjectBase? component = AssetLinks.Find(gameObject.Collection, pointer.FileID, pointer.PathID);
			if (component is null)
			{
				// The page of the object at least shows the number of the missing one.
				WriteComponent("Component", links.GetUrl(gameObject), null, FieldValues.None, "This component is not in the loaded files.");
			}
			else
			{
				FieldValues fields = Read(component, out string? problem);
				WriteComponent(AssetLinks.GetClassName(component), links.GetUrl(component), (component as IMonoBehaviour)?.ScriptP, fields, problem);
			}
		}
		writer.WriteEndArray();
	}

	private void WriteComponent(string className, string url, IMonoScript? script, FieldValues fields, string? problem)
	{
		writer.WriteStartObject();
		writer.WriteString("class"u8, className);
		writer.WriteString("url"u8, url);
		writer.WriteBoolean("on"u8, fields.IsEnabled ?? true);
		writer.WriteString("problem"u8, problem);
		writer.WriteBoolean("cut"u8, fields.IsCut);
		if (script is not null)
		{
			writer.WritePropertyName("script"u8);
			WriteScript(script);
		}
		writer.WritePropertyName("fields"u8);
		writer.WriteRawValue(fields.Json.Span, true);
		writer.WriteEndObject();
	}

	private void WriteScript(IMonoScript script)
	{
		writer.WriteStartObject();
		writer.WriteString("name"u8, AssetLinks.Shorten(script.ClassName_R));
		writer.WriteString("namespace"u8, AssetLinks.Shorten(script.Namespace));
		writer.WriteString("assembly"u8, AssetLinks.Shorten(script.GetAssemblyNameFixed()));
		writer.WriteString("url"u8, links.GetUrl(script));
		writer.WriteString("code"u8, $"{SceneViewerEndpoints.Urls.Script}?{SceneViewerRequest.PathParameter}={links.GetPath(script).ToJson().ToUrl()}");
		writer.WriteEndObject();
	}

	/// <summary>
	/// Reads the fields of one component. One that cannot be read says why, and the others are still there.
	/// </summary>
	private FieldValues Read(IUnityObjectBase component, out string? problem)
	{
		try
		{
			switch (component)
			{
				case IMonoBehaviour behaviour:
					IUnityAssetBase? structure = ReadStructure(behaviour, out problem);
					FieldValues fields = structure is null ? FieldValues.None : FieldValueWalker.Read(structure, behaviour.Collection, links);
					return fields with { IsEnabled = behaviour.Enabled != 0 };
				case RawDataObject:
					problem = $"The program could not read this {component.ClassName}.";
					return FieldValues.None;
				default:
					problem = null;
					return FieldValueWalker.Read(component, component.Collection, links);
			}
		}
		catch (Exception ex)
		{
			Logger.Warning(LogCategory.General, $"The scene viewer could not read the fields of {component.ClassName} {component.PathID} in {component.Collection.Name}: {ex}");
			problem = $"The fields could not be read: {ex.Message}";
			return FieldValues.None;
		}
	}

	/// <summary>
	/// Gets the fields of a script without changing it.
	/// </summary>
	private IUnityAssetBase? ReadStructure(IMonoBehaviour behaviour, out string? problem)
	{
		problem = null;
		// An export can load the fields at any moment, so this looks at them only once.
		IUnityAssetBase? structure = behaviour.Structure;
		switch (structure)
		{
			case UnloadedStructure unloaded:
				IUnityAssetBase? copy = unloaded.ReadCopy(out string? reason);
				if (copy is null)
				{
					problem = Explain(behaviour, reason);
				}
				return copy;
			case null:
				// An export already tried it and threw the data away.
				reason = null;
				lock (assemblyManager)
				{
					behaviour.ScriptP?.GetBehaviourType(assemblyManager, out reason);
				}
				problem = Explain(behaviour, reason);
				return null;
			default:
				return structure;
		}
	}

	private string Explain(IMonoBehaviour behaviour, string? reason)
	{
		if (behaviour.ScriptP is not { } script)
		{
			return "The script of this component is not in the loaded files.";
		}
		if (!assemblyManager.IsSet)
		{
			return "The scripts of this game are not loaded, so nobody knows the names of the fields.";
		}
		string name = AssetLinks.Shorten(script.GetFullName());
		if (ScriptSource.FindType(assemblyManager, script) is null)
		{
			return $"The class {name} is not in {script.GetAssemblyNameFixed()}.";
		}
		return reason is null
			? $"The data of this component does not fit to the fields of the class {name}."
			: $"The fields of the class {name} could not be read: {reason}";
	}
}
