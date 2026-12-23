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
			? Close(Require(map.Find(recovered.GetManagedType(type)), type.FullName), context)
			: original.GetManagedType(type, context);
	}

	public ManagedType GetType(TypeSignature type, ManagedMethod context)
	{
		return original.GetManagedType(type, context);
	}

	/// <summary>
	/// The type of a local variable of a recovered body.
	/// </summary>
	public ManagedType GetRecoveredType(TypeSignature type, ManagedMethod context)
	{
		return Close(Require(map.Find(recovered.GetManagedType(type)), type.FullName), context);
	}

	/// <summary>
	/// The instance of a generic method for all reference types, or the method itself if it is not generic. That is what is compared.
	/// </summary>
	public ManagedMethod GetInstance(ManagedMethod method)
	{
		MethodDefinition definition = method.Definition;
		return method.IsGeneric
			? original.GetManagedMethod(original.GetInstance(definition.DeclaringType!, [.. definition.DeclaringType!.GenericParameters.Select(original.GetSharedReference)]), definition,
				[.. definition.GenericParameters.Select(original.GetSharedReference)])
			: method;
	}

	public ManagedField GetField(IFieldDescriptor field, ManagedMethod context)
	{
		return IsRecovered(field)
			? Close(Require(map.Find(recovered.GetManagedField(field)), field.FullName), context)
			: original.GetManagedField(field, context);
	}

	public ManagedMethod GetMethod(IMethodDescriptor method, ManagedMethod context)
	{
		return IsRecovered(method)
			? Close(Require(map.Find(recovered.GetManagedMethod(method)), method.FullName), context)
			: original.GetManagedMethod(method, context);
	}

	/// <summary>
	/// Replaces the generic parameters of the method in which a member is named.
	/// </summary>
	private ManagedType Close(ManagedType type, ManagedMethod context)
	{
		return type.HasGenericParameters ? original.GetManagedType(type.Signature, context) : type;
	}

	private ManagedField Close(ManagedField field, ManagedMethod context)
	{
		return field.Owner.HasGenericParameters ? original.GetManagedField(Close(field.Owner, context), field.Definition) : field;
	}

	private ManagedMethod Close(ManagedMethod method, ManagedMethod context)
	{
		return method.Owner.HasGenericParameters || method.GenericArguments.Any(a => a.HasGenericParameters)
			? original.GetManagedMethod(Close(method.Owner, context), method.Definition, [.. method.GenericArguments.Select(a => Close(a, context))])
			: method;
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
