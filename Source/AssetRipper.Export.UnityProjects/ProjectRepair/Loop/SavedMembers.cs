using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Processing;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// The members that scenes and assets need: fields that Unity saves, and methods that are called by their names.
/// </summary>
/// <remarks>
/// They have to stay, because data and scenes are worth more than a script without errors.
/// </remarks>
/// <param name="gameData">The loaded game.</param>
internal sealed class SavedMembers(GameData gameData)
{
	private readonly Lazy<HashSet<(string Type, string Method)>> eventTargets = new(() => FindEventTargets(gameData));
	private readonly Lazy<IReadOnlySet<string>> animationFunctions = new(() => Collect(gameData).AnimationEventFunctions);

	/// <summary>
	/// Whether Unity saves a field. It does not have to be used by an asset of this game.
	/// </summary>
	public bool IsSaved(IField field)
	{
		if (field.IsStatic || field.IsConst || field.DeclaringTypeDefinition is not { } type || type.Kind is TypeKind.Enum)
		{
			return false;
		}
		TypeDefinition? definition = Find(type);
		FieldDefinition? fieldDefinition = definition?.Fields.FirstOrDefault(f => f.Name == field.Name);
		if (definition is null || fieldDefinition is null)
		{
			return true;
		}
		FieldSerializer serializer = new(gameData.ProjectVersion, gameData.AssemblyManager.RuntimeContext);
		if (serializer.TryCreateSerializableType(definition, out SerializableType? serializable, out _))
		{
			return serializable.Fields.Any(f => f.Name == field.Name);
		}
		// Generic types, and types with a field that cannot be understood.
		return !fieldDefinition.IsNotSerialized && !fieldDefinition.IsInitOnly
			&& (fieldDefinition.IsPublic || fieldDefinition.HasCustomAttribute("UnityEngine", "SerializeField") || fieldDefinition.HasCustomAttribute("UnityEngine", "SerializeReference"));
	}

	/// <summary>
	/// Whether an event in a scene or asset, or an animation, calls a method by its name.
	/// </summary>
	public bool IsCalledByAssets(IMethod method)
	{
		string name = method.Name;
		return animationFunctions.Value.Contains(name)
			|| eventTargets.Value.Contains((method.DeclaringTypeDefinition?.ReflectionName ?? "", name));
	}

	private TypeDefinition? Find(ITypeDefinition type)
	{
		string? assembly = type.ParentModule?.AssemblyName;
		return gameData.AssemblyManager.GetAssemblies()
			.Where(definition => definition.Name == assembly)
			.SelectMany(definition => definition.Modules)
			.SelectMany(module => module.GetAllTypes())
			.FirstOrDefault(definition => definition.FullName == type.ReflectionName);
	}

	/// <summary>
	/// The methods that events call, with all types of the hierarchy that can have them.
	/// </summary>
	private static HashSet<(string Type, string Method)> FindEventTargets(GameData gameData)
	{
		HashSet<(string Type, string Method)> targets = [];
		RuntimeContext? context = gameData.AssemblyManager.RuntimeContext;
		foreach (SerializedCallbackCollector.UnityEventCall call in Collect(gameData).UnityEventCalls)
		{
			IMonoScript script = call.TargetScript;
			ScriptIdentifier identifier = gameData.AssemblyManager.GetScriptID(script.GetAssemblyNameFixed(), script.Namespace.String, script.ClassName_R.String);
			TypeDefinition? type = identifier.IsDefault ? null : gameData.AssemblyManager.GetTypeDefinition(identifier);
			for (int depth = 0; type is not null && depth < 64; depth++)
			{
				targets.Add((type.FullName, call.MethodName));
				type = type.BaseType?.TryResolve(context, out TypeDefinition? baseType) is true ? baseType : null;
			}
		}
		return targets;
	}

	/// <remarks>
	/// This reads all components of the game, so it only happens when a repair wants to remove something.
	/// </remarks>
	private static SerializedCallbackCollector.Result Collect(GameData gameData)
	{
		lock (Results)
		{
			if (!Results.TryGetValue(gameData, out SerializedCallbackCollector.Result? result))
			{
				Logger.Info(LogCategory.Export, "Looking for methods that scenes and assets call by name...");
				result = SerializedCallbackCollector.Collect(gameData);
				Results.Add(gameData, result);
			}
			return result;
		}
	}

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameData, SerializedCallbackCollector.Result> Results = [];
}
