using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Gives the members that the IL of two builds names as members of one of them.
/// </summary>
internal sealed class MatchedMembers : IIlMembers
{
	private readonly ManagedModel recovered;
	private readonly ManagedModel original;
	private readonly MemberMap map;
	private readonly HashSet<ModuleDefinition> recoveredModules;

	/// <param name="recovered">The build with the recovered bodies.</param>
	/// <param name="original">The build with the original bodies, whose members are used.</param>
	/// <param name="map">Finds the members of the first build in the second one.</param>
	public MatchedMembers(ManagedModel recovered, ManagedModel original, MemberMap map)
	{
		this.recovered = recovered;
		this.original = original;
		this.map = map;
		recoveredModules = recovered == original ? [] : [.. recovered.Context.GetLoadedAssemblies().SelectMany(a => a.Modules)];
	}

	public ManagedType GetType(ITypeDefOrRef type, ManagedMethod context)
	{
		return IsRecovered(type)
			? Require(map.Find(recovered.GetManagedType(type)), type.FullName)
			: original.GetManagedType(type, context);
	}

	public ManagedType GetType(TypeSignature type, ManagedMethod context)
	{
		return original.GetManagedType(type, context);
	}

	/// <summary>
	/// The type of a local variable of a recovered body.
	/// </summary>
	public ManagedType GetRecoveredType(TypeSignature type)
	{
		return Require(map.Find(recovered.GetManagedType(type)), type.FullName);
	}

	public ManagedField GetField(IFieldDescriptor field, ManagedMethod context)
	{
		return IsRecovered(field)
			? Require(map.Find(recovered.GetManagedField(field)), field.FullName)
			: original.GetManagedField(field, context);
	}

	public ManagedMethod GetMethod(IMethodDescriptor method, ManagedMethod context)
	{
		return IsRecovered(method)
			? Require(map.Find(recovered.GetManagedMethod(method)), method.FullName)
			: original.GetManagedMethod(method, context);
	}

	private bool IsRecovered(IMemberDescriptor member)
	{
		return (member as IModuleProvider)?.ContextModule is { } module && recoveredModules.Contains(module);
	}

	private static T Require<T>(T? member, string name) where T : class
	{
		return member ?? throw new StubException(StubReason.UnresolvedMetadata, $"{name} is not in the original build");
	}
}
