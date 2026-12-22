using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The methods that IL2CPP replaces by functions of the C library where they are called.
/// </summary>
/// <remarks>
/// <para>
/// They are in <c>System.Math</c> for 64 bits and in <c>System.MathF</c> and <c>UnityEngine.Mathf</c> for 32. IL2CPP looks at the full
/// name and the parameters of the method, and so does this class. The runtime still initializes the class of the method first, if it has a static
/// constructor.
/// </para>
/// <para>
/// So the machine code does not say which of the two classes for 32 bits the source uses. Both mean the same, and Unity scripts use
/// the one of Unity.
/// </para>
/// </remarks>
internal sealed class NumberMethods
{
	private const string SystemNamespace = "System";
	private const string UnityNamespace = "UnityEngine";

	/// <summary>
	/// The methods with one or two floating-point parameters, by the names of their class and themselves.
	/// </summary>
	private static readonly FrozenDictionary<(string Type, string Method), NumberFunction> Functions = CreateFunctions();

	private readonly ManagedModel model;
	private readonly ConcurrentDictionary<(NumberFunction, int), ImmutableArray<ManagedMethod>> methods = new();
	private readonly Lazy<TypeDefinition?> unityType;

	/// <param name="model">The types and members of the game.</param>
	public NumberMethods(ManagedModel model)
	{
		this.model = model;
		unityType = new Lazy<TypeDefinition?>(FindUnityType);
	}

	/// <summary>
	/// The function that takes the place of a method, or null if the method is called like any other.
	/// </summary>
	public static NumberFunction? Find(ManagedMethod method)
	{
		if (method.HasThis || method.ReturnType.Kind is not ManagedTypeKind.Float || method.Owner.Definition is not { DeclaringType: null } type || type.Name is not { } name
			|| !Functions.TryGetValue((name.Value, method.Name), out NumberFunction function))
		{
			return null;
		}
		(string @namespace, int width) = name.Value switch
		{
			"Math" => (SystemNamespace, 64),
			"MathF" => (SystemNamespace, 32),
			_ => (UnityNamespace, 32),
		};
		// The absolute number is the only one that System.Math has for 32 bits.
		width = function is NumberFunction.Absolute ? method.ReturnType.Width : width;
		return type.Namespace?.Value == @namespace
			&& method.ReturnType.Width == width
			&& method.ArgumentTypes.Length == FloatRules.GetOperandCount(function)
			&& method.ArgumentTypes.All(t => t == method.ReturnType)
			&& IsInRightAssembly(type, @namespace)
			? function
			: null;
	}

	/// <summary>
	/// The methods of the game for a function. The first one is what a script would call.
	/// </summary>
	/// <param name="function">The function.</param>
	/// <param name="width">The number of bits of its operands and its result.</param>
	public ImmutableArray<ManagedMethod> FindAll(NumberFunction function, int width)
	{
		return methods.GetOrAdd((function, width), key => [.. FindMethods(key.Item1, key.Item2)]);
	}

	private IEnumerable<ManagedMethod> FindMethods(NumberFunction function, int width)
	{
		TypeDefinition? math = FindSystemType("Math");
		IEnumerable<TypeDefinition?> types = width == 32 ? [unityType.Value, FindSystemType("MathF"), math] : [math];
		foreach (TypeDefinition type in types.OfType<TypeDefinition>())
		{
			foreach (MethodDefinition definition in type.Methods.Where(m => m.IsStatic && m.GenericParameters.Count == 0 && m.Parameters.Count is 1 or 2))
			{
				if (Functions.TryGetValue((type.Name!.Value, definition.Name!.Value), out NumberFunction candidate) && candidate == function
					&& model.GetManagedMethod(definition) is { } method && method.ReturnType.Width == width && Find(method) == function)
				{
					yield return method;
				}
			}
		}
	}

	private TypeDefinition? FindSystemType(string name)
	{
		return model.ObjectType.Definition!.DeclaringModule!.TopLevelTypes.FirstOrDefault(t => t.Name == name && t.Namespace == SystemNamespace);
	}

	private TypeDefinition? FindUnityType()
	{
		return model.Context.GetLoadedAssemblies()
			.Where(a => IsUnityAssembly(a.Name?.Value))
			.SelectMany(a => a.Modules)
			.SelectMany(m => m.TopLevelTypes)
			.FirstOrDefault(t => t.Name == "Mathf" && t.Namespace == UnityNamespace);
	}

	private static bool IsInRightAssembly(TypeDefinition type, string @namespace)
	{
		return @namespace == SystemNamespace
			? type.DeclaringModule!.TopLevelTypes.Any(t => t.Name == "Object" && t.Namespace == SystemNamespace && t.BaseType is null)
			: IsUnityAssembly(type.DeclaringModule?.Assembly?.Name?.Value);
	}

	private static bool IsUnityAssembly(string? name)
	{
		return name is "UnityEngine.CoreModule" or "UnityEngine";
	}

	private static FrozenDictionary<(string, string), NumberFunction> CreateFunctions()
	{
		Dictionary<(string, string), NumberFunction> functions = [];
		foreach (string type in new[] { "Math", "MathF", "Mathf" })
		{
			bool isUnity = type is "Mathf";
			functions.Add((type, "Abs"), NumberFunction.Absolute);
			functions.Add((type, "Sqrt"), NumberFunction.SquareRoot);
			functions.Add((type, "Floor"), NumberFunction.Floor);
			functions.Add((type, isUnity ? "Ceil" : "Ceiling"), NumberFunction.Ceiling);
			functions.Add((type, "Round"), NumberFunction.RoundToEven);
			functions.Add((type, "Sin"), NumberFunction.Sine);
			functions.Add((type, "Cos"), NumberFunction.Cosine);
			functions.Add((type, "Tan"), NumberFunction.Tangent);
			functions.Add((type, "Asin"), NumberFunction.ArcSine);
			functions.Add((type, "Acos"), NumberFunction.ArcCosine);
			functions.Add((type, "Atan"), NumberFunction.ArcTangent);
			functions.Add((type, "Atan2"), NumberFunction.ArcTangentOfPoint);
			functions.Add((type, "Exp"), NumberFunction.Exponential);
			functions.Add((type, "Log10"), NumberFunction.Logarithm10);
			functions.Add((type, "Pow"), NumberFunction.Power);
			functions.Add((type, "Log"), NumberFunction.Logarithm);
			if (!isUnity)
			{
				functions.Add((type, "Sinh"), NumberFunction.HyperbolicSine);
				functions.Add((type, "Cosh"), NumberFunction.HyperbolicCosine);
				functions.Add((type, "Tanh"), NumberFunction.HyperbolicTangent);
			}
		}
		return functions.ToFrozenDictionary();
	}
}
