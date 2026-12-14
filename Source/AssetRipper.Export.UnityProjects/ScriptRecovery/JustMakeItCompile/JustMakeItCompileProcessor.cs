using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.CIL;
using AssetRipper.Export.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using System.Diagnostics;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;

/// <summary>
/// "Just Make It Compile": replaces the method bodies of game-owned assemblies with compile-safe stubs,
/// while keeping everything Unity needs to load scenes, prefabs and assets.
/// </summary>
/// <remarks>
/// Kept: every type, base type, interface, field, attribute, property, event and method signature, so serialized fields,
/// Unity callbacks and UnityEvent/AnimationEvent targets survive. Compiler-generated accessors keep their exact bodies.
/// Removed: method bodies, static constructors (so no initialization code runs in the editor) and compiler-generated
/// closure and state machine classes, which only served the removed bodies.
/// Package, engine and framework assemblies are never stubbed: package code is restored by the package manager or exported as before.
/// </remarks>
public sealed class JustMakeItCompileProcessor(FullConfiguration settings) : IAssetProcessor
{
	private static readonly HashSet<string> UnityCallbacks = new(StringComparer.Ordinal)
	{
		"Awake", "Start", "Update", "FixedUpdate", "LateUpdate", "OnEnable", "OnDisable", "OnDestroy", "Reset", "OnValidate", "OnGUI",
		"OnApplicationPause", "OnApplicationFocus", "OnApplicationQuit", "OnTriggerEnter", "OnTriggerExit", "OnTriggerStay",
		"OnCollisionEnter", "OnCollisionExit", "OnCollisionStay", "OnTriggerEnter2D", "OnTriggerExit2D", "OnTriggerStay2D",
		"OnCollisionEnter2D", "OnCollisionExit2D", "OnCollisionStay2D", "OnBecameVisible", "OnBecameInvisible", "OnDrawGizmos",
		"OnDrawGizmosSelected", "OnMouseDown", "OnMouseUp", "OnMouseEnter", "OnMouseExit", "OnRenderObject", "OnWillRenderObject",
		"OnAnimatorMove", "OnAnimatorIK", "OnParticleCollision", "OnTransformParentChanged", "OnTransformChildrenChanged",
		"OnBeforeTransformParentChanged", "OnRectTransformDimensionsChange", "OnCanvasGroupChanged", "OnControllerColliderHit",
		"OnJointBreak", "OnJointBreak2D", "OnPreRender", "OnPostRender", "OnPreCull", "OnRenderImage", "OnLevelWasLoaded",
		"OnServerInitialized", "OnConnectedToServer", "OnDisconnectedFromServer",
	};

	public void Process(GameData gameData)
	{
		IAssemblyManager manager = gameData.AssemblyManager;
		if (!manager.IsSet)
		{
			Logger.Info(LogCategory.Processing, "Just Make It Compile: no assemblies are loaded, so scripts are exported as empty MonoBehaviours.");
			return;
		}
		Stopwatch stopwatch = Stopwatch.StartNew();
		Logger.Info(LogCategory.Processing, "Just Make It Compile: generating compile-safe script shells");

		ScriptRecoveryContext context = ScriptRecoveryContext.Get(gameData, settings);
		ShellGenerationReport report = new();
		context.ShellReport = report;

		List<AssemblyDefinition> targets = [];
		foreach (AssemblyDefinition assembly in manager.GetAssemblies().OrderBy(a => a.Name?.ToString(), StringComparer.Ordinal))
		{
			string name = assembly.Name?.ToString() ?? "";
			ScriptOwnership ownership = context.GetOwnership(name);
			ShellGenerationReport.AssemblyEntry entry = Decide(name, ownership, context);
			report.Assemblies.Add(entry);
			if (entry.Shelled)
			{
				targets.Add(assembly);
			}
		}

		// Callbacks are collected before anything changes, while the serialized layouts are intact.
		SerializedCallbackCollector.Result callbacks = SerializedCallbackCollector.Collect(gameData);

		manager.ClearStreamCache();
		foreach (AssemblyDefinition assembly in targets)
		{
			foreach (ModuleDefinition module in assembly.Modules)
			{
				try
				{
					ShellModule(module, report);
				}
				catch (Exception ex)
				{
					// One broken module must not stop the others.
					report.Warnings.Add($"{assembly.Name}: shell generation failed partway ({ex.Message}); the module may be partly shelled.");
					Logger.Warning(LogCategory.Processing, $"Just Make It Compile could not shell {assembly.Name}: {ex}");
				}
			}
		}

		ApplyCallbacks(callbacks, manager, targets, report);
		StubRecoveredBodies(manager, targets, report);
		Logger.Info(LogCategory.Processing, $"Just Make It Compile: {targets.Count} assemblies, {report.TypesKept} types, {report.MethodsStubbed} methods stubbed, {report.SerializedFieldsKept} serialized fields kept in {stopwatch.ElapsedMilliseconds} ms");
	}

	private ShellGenerationReport.AssemblyEntry Decide(string name, ScriptOwnership ownership, ScriptRecoveryContext context)
	{
		bool decompiled = settings.ExportSettings.ScriptExportMode == ScriptExportMode.Decompiled;
		switch (ownership)
		{
			case ScriptOwnership.GameSource:
				return new(name, ownership, true, "game source");
			case ScriptOwnership.UnityPackage:
				if (context.PackagePlan.IsRestored(name))
				{
					return new(name, ownership, false, "package script: restored from the package manager");
				}
				// A shell would be a fake copy of the package, and decompiled package code often does not compile,
				// so in Decompiled mode the game's own compiled assembly is exported, as Hybrid mode does.
				return decompiled
					? new(name, ownership, false, "package script: exported as the game's compiled DLL, because decompiled package code often does not compile (enable Restore Package Script References to restore the real package)", KeptCompiled: true)
					: new(name, ownership, false, "package script: exported as before (enable Restore Package Script References to restore the real package)");
			case ScriptOwnership.KnownThirdParty:
			case ScriptOwnership.UnknownExternal:
				// Precompiled libraries need no compilation when they are exported as DLLs, so they are kept intact.
				return decompiled
					? new(name, ownership, true, "compatibility shell: decompiled external library (replace it with the real library to restore behavior)")
					: new(name, ownership, false, "external library: exported as a DLL");
			default:
				return new(name, ownership, false, "engine or framework assembly");
		}
	}

	private static void ShellModule(ModuleDefinition module, ShellGenerationReport report)
	{
		// Unity runs IL post-processors, such as Netcode for GameObjects', again when it compiles the project. What they added to the
		// compiled game code must not be in the source: it would exist twice, or use package internals that source code cannot reach.
		foreach (TypeDefinition generated in module.TopLevelTypes.Where(t => t.Namespace?.Value == "__GEN").ToList())
		{
			module.TopLevelTypes.Remove(generated);
			report.PostProcessorMembersRemoved++;
		}

		List<TypeDefinition> types = module.GetAllTypes().ToList();
		foreach (TypeDefinition type in types)
		{
			if (CompilerPatterns.IsCompilerGeneratedImplementationType(type))
			{
				continue;
			}
			report.TypesKept++;
			if (type.IsValueType && type.IsAbstract)
			{
				// Metadata can mark a struct abstract, which C# cannot express.
				type.IsAbstract = false;
				report.Repairs.Add($"{type.FullName}: removed 'abstract' from a struct");
			}
			List<string> baseTypes = GetBaseTypeNames(type);
			bool isMonoBehaviour = baseTypes.Contains("UnityEngine.MonoBehaviour");
			bool isUnityObject = isMonoBehaviour || baseTypes.Contains("UnityEngine.ScriptableObject") || baseTypes.Contains("UnityEngine.Object");
			bool isSerializable = (type.Attributes & TypeAttributes.Serializable) != 0;
			if (isUnityObject || isSerializable)
			{
				if (isSerializable && !isUnityObject)
				{
					report.SerializableTypesKept++;
				}
				report.SerializedFieldsKept += type.Fields.Count(CompilerPatterns.IsSerializedByUnity);
			}

			ShellMethods(type, isMonoBehaviour, baseTypes.Contains("Unity.Netcode.NetworkBehaviour"), report);
		}
		RemoveUnusedCompilerGeneratedTypes(module, report);

		// Closure and state machine classes that are still referenced, for example by a field, keep only their structure too.
		foreach (TypeDefinition type in module.GetAllTypes().Where(CompilerPatterns.IsCompilerGeneratedImplementationType).ToList())
		{
			ShellMethods(type, false, false, report);
		}
	}

	/// <summary>
	/// Methods that Netcode for GameObjects' IL post-processor adds to compiled network behaviours.
	/// </summary>
	private static bool IsNetcodePostProcessorMethod(MethodDefinition method)
	{
		string name = method.Name?.Value ?? "";
		return name is "__initializeVariables" or "__initializeRpcs" or "__getTypeName"
			|| name.StartsWith("__rpc_handler_", StringComparison.Ordinal)
			|| (method.IsStatic && name.StartsWith("InitializeRPCS_", StringComparison.Ordinal));
	}

	private static void ShellMethods(TypeDefinition type, bool isMonoBehaviour, bool isNetworkBehaviour, ShellGenerationReport report)
	{
		Dictionary<MethodDefinition, (FieldDefinition Field, bool IsAdd)> eventAccessors = [];
		foreach (EventDefinition @event in type.Events)
		{
			if (CompilerPatterns.GetFieldLikeEventBackingField(@event) is { } field)
			{
				if (@event.AddMethod is { } add)
				{
					eventAccessors[add] = (field, true);
				}
				if (@event.RemoveMethod is { } remove)
				{
					eventAccessors[remove] = (field, false);
				}
			}
		}

		foreach (MethodDefinition method in type.Methods.ToList())
		{
			if (method.IsConstructor && method.IsStatic)
			{
				// Static initialization could run arbitrary code when the editor loads the assembly.
				type.Methods.Remove(method);
				report.StaticConstructorsRemoved++;
				continue;
			}
			if (isNetworkBehaviour && IsNetcodePostProcessorMethod(method))
			{
				type.Methods.Remove(method);
				report.PostProcessorMembersRemoved++;
				continue;
			}
			if (method.CilMethodBody is null)
			{
				continue; // abstract, extern, runtime-implemented
			}
			if (type.IsValueType && method.IsConstructor && method.Parameters.Count == 0)
			{
				// C# before version 10 cannot declare a parameterless struct constructor; the implicit one remains.
				type.Methods.Remove(method);
				report.Repairs.Add($"{type.FullName}: removed the explicit parameterless struct constructor");
				continue;
			}
			if (isMonoBehaviour && UnityCallbacks.Contains(method.Name ?? ""))
			{
				report.UnityCallbacksKept++;
			}
			if (eventAccessors.TryGetValue(method, out (FieldDefinition Field, bool IsAdd) accessor)
				&& CompilerPatterns.TryFillFieldLikeEventAccessor(method, accessor.Field, accessor.IsAdd))
			{
				report.AccessorsKept++;
				continue;
			}
			if (CompilerPatterns.IsAutoPropertyAccessor(method))
			{
				// The minimal implementation keeps the backing field access of auto-properties.
				report.AccessorsKept++;
				method.ReplaceMethodBodyWithMinimalImplementation();
				continue;
			}

			CompilerPatterns.RemoveStateMachineAttributes(method);
			TypeSignature? returnType = method.Signature?.ReturnType;
			if (returnType is ByReferenceTypeSignature)
			{
				// There is no default value to return by reference before C# 11.
				method.ReplaceMethodBodyWithThrowNull();
				report.RefReturnsStubbed++;
				continue;
			}
			if (CompilerPatterns.IsEnumeratorType(returnType))
			{
				report.IteratorsStubbed++;
			}
			else if (CompilerPatterns.IsTaskType(returnType))
			{
				report.AsyncMethodsStubbed++;
			}
			if (method.Parameters.Any(p => p.Definition?.IsOut == true))
			{
				report.OutParametersInitialized++;
			}
			method.ReplaceMethodBodyWithMinimalImplementation();
			if (method.IsConstructor)
			{
				report.ConstructorsStubbed++;
			}
			else
			{
				report.MethodsStubbed++;
			}
		}
	}

	/// <summary>
	/// Recovered method implementations are not exported with this option, so the bodies Level 3 recovered in assemblies
	/// that are not shelled, such as precompiled libraries exported as DLLs, get stubs too. Compiler-generated accessors
	/// are kept, as they are in shells.
	/// </summary>
	private static void StubRecoveredBodies(IAssemblyManager manager, List<AssemblyDefinition> shelled, ShellGenerationReport report)
	{
		HashSet<AssemblyDefinition> shelledSet = new(shelled);
		foreach (AssemblyDefinition assembly in manager.GetAssemblies())
		{
			if (shelledSet.Contains(assembly))
			{
				continue;
			}
			foreach (MethodDefinition method in assembly.Modules.SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods))
			{
				if (Level3.Level3OutputFormat.TryGetRecoveredBody(method, out Level3.Level3OutputFormat.RecoveredBody? recovered)
					&& recovered.Pattern is not ("auto-property accessor" or "field-like event accessor")
					&& method.CilMethodBody is not null)
				{
					method.ReplaceMethodBodyWithMinimalImplementation();
					report.RecoveredBodiesStubbed++;
				}
			}
		}
	}

	/// <summary>
	/// Removes closure, iterator and async state machine classes that nothing refers to anymore.
	/// </summary>
	private static void RemoveUnusedCompilerGeneratedTypes(ModuleDefinition module, ShellGenerationReport report)
	{
		List<TypeDefinition> candidates = module.GetAllTypes().Where(CompilerPatterns.IsCompilerGeneratedImplementationType).ToList();
		if (candidates.Count == 0)
		{
			return;
		}
		HashSet<TypeDefinition> removed = new(candidates);
		HashSet<string> referenced = new(StringComparer.Ordinal);
		foreach (TypeDefinition type in module.GetAllTypes())
		{
			if (IsInsideRemoved(type, removed))
			{
				continue;
			}
			CollectReferences(type, referenced);
		}
		foreach (TypeDefinition type in candidates)
		{
			if (referenced.Contains(type.FullName))
			{
				continue;
			}
			if (type.DeclaringType is { } parent)
			{
				if (parent.NestedTypes.Remove(type))
				{
					report.CompilerGeneratedTypesRemoved++;
				}
			}
			else if (module.TopLevelTypes.Remove(type))
			{
				report.CompilerGeneratedTypesRemoved++;
			}
		}
	}

	private static bool IsInsideRemoved(TypeDefinition type, HashSet<TypeDefinition> removed)
	{
		for (TypeDefinition? current = type; current is not null; current = current.DeclaringType)
		{
			if (removed.Contains(current))
			{
				return true;
			}
		}
		return false;
	}

	private static void CollectReferences(TypeDefinition type, HashSet<string> names)
	{
		if (type.BaseType is not null)
		{
			CompilerPatterns.CollectTypeNames(type.BaseType.ToTypeSignature(false), names);
		}
		foreach (InterfaceImplementation implementation in type.Interfaces)
		{
			if (implementation.Interface is not null)
			{
				CompilerPatterns.CollectTypeNames(implementation.Interface.ToTypeSignature(false), names);
			}
		}
		foreach (FieldDefinition field in type.Fields)
		{
			CompilerPatterns.CollectTypeNames(field.Signature?.FieldType, names);
		}
		foreach (MethodDefinition method in type.Methods)
		{
			if (method.Signature is null)
			{
				continue;
			}
			CompilerPatterns.CollectTypeNames(method.Signature.ReturnType, names);
			foreach (TypeSignature parameter in method.Signature.ParameterTypes)
			{
				CompilerPatterns.CollectTypeNames(parameter, names);
			}
			if (method.CilMethodBody is { } body)
			{
				foreach (CilInstruction instruction in body.Instructions)
				{
					switch (instruction.Operand)
					{
						case ITypeDefOrRef typeOperand:
							CompilerPatterns.CollectTypeNames(typeOperand.ToTypeSignature(false), names);
							break;
						case IMethodDescriptor methodOperand when methodOperand.DeclaringType is { } declaringType:
							AddDescriptorName(declaringType, names);
							break;
						case IFieldDescriptor fieldOperand when fieldOperand.DeclaringType is { } fieldDeclaringType:
							AddDescriptorName(fieldDeclaringType, names);
							break;
					}
				}
			}
		}
		foreach (PropertyDefinition property in type.Properties)
		{
			CompilerPatterns.CollectTypeNames(property.Signature?.ReturnType, names);
		}
		foreach (EventDefinition @event in type.Events)
		{
			if (@event.EventType is not null)
			{
				CompilerPatterns.CollectTypeNames(@event.EventType.ToTypeSignature(false), names);
			}
		}
	}

	private static void AddDescriptorName(ITypeDescriptor type, HashSet<string> names)
	{
		if (type is TypeSpecification { Signature: { } signature })
		{
			CompilerPatterns.CollectTypeNames(signature, names);
		}
		else
		{
			names.Add(type.FullName);
		}
	}

	private static void ApplyCallbacks(SerializedCallbackCollector.Result callbacks, IAssemblyManager manager, List<AssemblyDefinition> targets, ShellGenerationReport report)
	{
		Dictionary<string, AssemblyDefinition> assemblies = manager.GetAssemblies()
			.Where(a => a.Name is not null)
			.DistinctBy(a => a.Name!.ToString())
			.ToDictionary(a => a.Name!.ToString(), StringComparer.Ordinal);
		HashSet<AssemblyDefinition> shelled = new(targets);

		HashSet<(string, string)> seen = [];
		foreach (SerializedCallbackCollector.UnityEventCall call in callbacks.UnityEventCalls)
		{
			IMonoScript script = call.TargetScript;
			string typeName = script.Namespace.String.Length == 0 ? script.ClassName_R.String : $"{script.Namespace}.{script.ClassName_R}";
			if (!seen.Add((typeName, call.MethodName)))
			{
				continue;
			}
			TypeDefinition? type = assemblies.TryGetValue(script.GetAssemblyNameFixed(), out AssemblyDefinition? assembly)
				? assembly.Modules.SelectMany(m => m.TopLevelTypes).FirstOrDefault(t => (t.Namespace?.Value ?? "") == script.Namespace.String && t.Name == script.ClassName_R.String)
				: null;
			bool present = type is not null && HasMethod(type, call.MethodName);
			bool added = false;
			if (!present && type is not null && assembly is not null && shelled.Contains(assembly))
			{
				added = TryAddCallbackStub(type, call, assemblies.Values);
			}
			report.UnityEventTargets.Add((typeName, call.MethodName, present || added, added));
		}

		HashSet<string> methodNames = new(StringComparer.Ordinal);
		foreach (AssemblyDefinition assembly in assemblies.Values)
		{
			foreach (TypeDefinition type in assembly.Modules.SelectMany(m => m.GetAllTypes()))
			{
				foreach (MethodDefinition method in type.Methods)
				{
					if (method.Name is { } name)
					{
						methodNames.Add(name);
					}
				}
			}
		}
		foreach (string function in callbacks.AnimationEventFunctions)
		{
			report.AnimationEventTargets.Add((function, methodNames.Contains(function)));
		}
	}

	private static bool HasMethod(TypeDefinition type, string name)
	{
		for (TypeDefinition? current = type; current is not null; current = SafeResolve(current.BaseType))
		{
			if (current.Methods.Any(m => m.Name == name))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Adds an empty method for a UnityEvent target that the build stripped, using the argument type from the serialized call.
	/// </summary>
	private static bool TryAddCallbackStub(TypeDefinition type, SerializedCallbackCollector.UnityEventCall call, IEnumerable<AssemblyDefinition> assemblies)
	{
		ModuleDefinition module = type.DeclaringModule!;
		CorLibTypeFactory corLib = module.CorLibTypeFactory;
		TypeSignature? parameter;
		switch (call.Mode)
		{
			case SerializedCallbackCollector.ListenerMode.Void:
				parameter = null;
				break;
			case SerializedCallbackCollector.ListenerMode.Int:
				parameter = corLib.Int32;
				break;
			case SerializedCallbackCollector.ListenerMode.Float:
				parameter = corLib.Single;
				break;
			case SerializedCallbackCollector.ListenerMode.String:
				parameter = corLib.String;
				break;
			case SerializedCallbackCollector.ListenerMode.Bool:
				parameter = corLib.Boolean;
				break;
			case SerializedCallbackCollector.ListenerMode.Object:
				TypeDefinition? unityObject = assemblies
					.SelectMany(a => a.Modules)
					.SelectMany(m => m.TopLevelTypes)
					.FirstOrDefault(t => t.Namespace == "UnityEngine" && t.Name == "Object");
				if (unityObject is null)
				{
					return false;
				}
				parameter = module.DefaultImporter.ImportType(unityObject).ToTypeSignature(false);
				break;
			default:
				// Dynamic calls take the event's own argument types, which are not known here.
				return false;
		}

		MethodSignature signature = parameter is null
			? MethodSignature.CreateInstance(corLib.Void)
			: MethodSignature.CreateInstance(corLib.Void, [parameter]);
		MethodDefinition stub = new(call.MethodName, MethodAttributes.Public | MethodAttributes.HideBySig, signature);
		if (parameter is not null)
		{
			stub.ParameterDefinitions.Add(new ParameterDefinition(1, "value", default));
		}
		stub.CilMethodBody = new CilMethodBody();
		stub.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
		type.Methods.Add(stub);
		return true;
	}

	/// <summary>
	/// The full names of the base types, as far as they can be resolved.
	/// </summary>
	private static List<string> GetBaseTypeNames(TypeDefinition type)
	{
		List<string> names = [];
		ITypeDefOrRef? current = type.BaseType;
		for (int depth = 0; current is not null && depth < 64; depth++)
		{
			names.Add(current is TypeSpecification { Signature: GenericInstanceTypeSignature generic } ? generic.GenericType.FullName : current.FullName);
			current = SafeResolve(current)?.BaseType;
		}
		return names;
	}

	private static TypeDefinition? SafeResolve(ITypeDefOrRef? type)
	{
		if (type is null)
		{
			return null;
		}
		try
		{
			return type.ContextModule?.RuntimeContext is { } context ? type.Resolve(context) : null;
		}
		catch (Exception)
		{
			return null;
		}
	}
}
