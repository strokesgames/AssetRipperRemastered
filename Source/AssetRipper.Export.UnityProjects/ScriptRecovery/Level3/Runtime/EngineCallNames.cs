using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Frozen;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Finds the managed method for the name with which generated code looks up a function of the engine.
/// </summary>
/// <remarks>
/// <para>
/// The body of such a method has no IL. Where the compiler puts it into another method, the name is all that is left of it, for example
/// <c>UnityEngine.Transform::get_position_Injected(UnityEngine.Vector3&amp;)</c>. The parameters are not always part of the name.
/// </para>
/// <para>
/// A name that fits several methods, or none, gives none.
/// </para>
/// </remarks>
internal sealed class EngineCallNames
{
	private const string Separator = "::";

	private readonly ManagedModel model;
	private readonly Lazy<FrozenDictionary<string, MethodDefinition?>> methods;

	/// <param name="model">The model of the game.</param>
	/// <param name="isInternalCall">Whether the engine implements a method. The assemblies that Cpp2IL builds do not say so.</param>
	public EngineCallNames(ManagedModel model, Func<MethodDefinition, bool> isInternalCall)
	{
		this.model = model;
		methods = new Lazy<FrozenDictionary<string, MethodDefinition?>>(() => IndexMethods(model.Context.GetLoadedAssemblies(), isInternalCall));
	}

	/// <summary>
	/// The method with a name, or null.
	/// </summary>
	public ManagedMethod? Find(string name)
	{
		return methods.Value.TryGetValue(name, out MethodDefinition? method) && method is not null
			? model.GetManagedMethod(method)
			: null;
	}

	private static FrozenDictionary<string, MethodDefinition?> IndexMethods(IEnumerable<AssemblyDefinition> assemblies, Func<MethodDefinition, bool> isInternalCall)
	{
		Dictionary<string, MethodDefinition?> result = new(StringComparer.Ordinal);
		foreach (MethodDefinition method in assemblies.SelectMany(a => a.Modules).SelectMany(m => m.GetAllTypes()).SelectMany(t => t.Methods))
		{
			if (!isInternalCall(method) || method.GenericParameters.Count > 0 || method.DeclaringType!.GenericParameters.Count > 0)
			{
				continue;
			}
			// The runtime separates the names of nested types with a slash, as the metadata of the core library's tools do.
			string name = $"{method.DeclaringType.FullName.Replace('+', '/')}{Separator}{method.Name}";
			string parameters = string.Join(",", method.Signature!.ParameterTypes.Select(p => p.FullName.Replace('+', '/')));
			Add(name, method);
			Add($"{name}({parameters})", method);
		}
		return result.ToFrozenDictionary(StringComparer.Ordinal);

		void Add(string name, MethodDefinition method)
		{
			result[name] = result.ContainsKey(name) ? null : method;
		}
	}
}
