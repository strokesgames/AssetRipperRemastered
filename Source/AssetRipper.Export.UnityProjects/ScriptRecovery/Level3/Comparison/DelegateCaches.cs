using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Makes every use of a lambda expression look like the first one.
/// </summary>
/// <remarks>
/// A compiler can keep the delegate of a lambda expression in a field, so that it only has to be created once. Another one does it in
/// another class, or not at all. Nothing in the source can see that.
/// </remarks>
/// <param name="decisions">Chooses the way at all other branches.</param>
internal sealed class DelegateCaches(IIlDecisions decisions) : IIlDecisions
{
	public bool Decide(Term condition)
	{
		return ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) && tested.Kind is TermKind.Load && IsCache(tested.Arguments[1])
			? isZeroIfTrue
			: decisions.Decide(condition);
	}

	/// <summary>
	/// Whether an address is that of a field in which a compiler keeps a delegate.
	/// </summary>
	public static bool IsCache(Term address)
	{
		return address is { Kind: TermKind.FieldAddress, Tag: ManagedField field }
			&& (IsCache(field.Definition) || (MatchedMembers.IsOnlyInRecovered(field) && SourceNames.IsClosure(field.Owner.Definition!) && field.Type.Definition is { } type && IsDelegate(type)));
	}

	/// <summary>
	/// Whether a compiler keeps a delegate in a field. An obfuscator can have changed the name, but not the attribute. The field of an event has
	/// the attribute too, and the name of the event. If only one of the two names was changed, the method that adds a listener still uses it.
	/// </summary>
	public static bool IsCache(FieldDefinition field)
	{
		string name = field.Name!;
		return name.StartsWith("<>9__", StringComparison.Ordinal)
			|| (name.StartsWith("<>f__", StringComparison.Ordinal) && name.Contains("$cache", StringComparison.Ordinal))
			|| name.Contains("CachedAnonymousMethodDelegate", StringComparison.Ordinal)
			|| (field.IsStatic && field.CustomAttributes.Any(a => a.Constructor?.DeclaringType?.Name == "CompilerGeneratedAttribute") && IsDelegate(field) && field.DeclaringType?.Events.Any(e => e.Name == field.Name || Uses(e.AddMethod, field)) is false)
			|| KeptDelegates.Contains(field);
	}

	private static bool Uses(MethodDefinition? method, FieldDefinition field)
	{
		return method?.CilMethodBody is { } body && body.Instructions.Any(i => i.Operand is IFieldDescriptor used && used.Name == field.Name);
	}

	/// <summary>
	/// Whether a field has the type of a delegate.
	/// </summary>
	public static bool IsDelegate(FieldDefinition field)
	{
		return field.Signature?.FieldType.GetUnderlyingTypeDefOrRef() is { } type && type.TryResolve(field.DeclaringModule?.RuntimeContext, out TypeDefinition? definition) && IsDelegate(definition);
	}

	private static bool IsDelegate(TypeDefinition type)
	{
		return type.BaseType is { Namespace.Value: "System", Name.Value: nameof(MulticastDelegate) };
	}
}
