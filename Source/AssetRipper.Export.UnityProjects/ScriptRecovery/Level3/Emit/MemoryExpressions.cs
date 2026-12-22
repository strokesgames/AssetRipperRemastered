using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Reads and writes fields.
/// </summary>
internal sealed class MemoryExpressions
{
	private readonly ExpressionBuilder builder;
	private readonly EmissionRules rules;

	public MemoryExpressions(ExpressionBuilder builder, EmissionRules rules)
	{
		this.builder = builder;
		this.rules = rules;
	}

	/// <summary>
	/// Reads the field of a load.
	/// </summary>
	public IlExpression BuildLoad(Term load)
	{
		Term address = load.Arguments[1];
		ManagedField field = GetField(address, (ManagedType)load.Tag!);
		if (rules.FindAccessor(field, false) is { } getter)
		{
			return BuildAccessorCall(getter, field.IsStatic ? null : address.Arguments[0], [], load);
		}
		if (field.IsStatic)
		{
			rules.CheckRead(field, null);
			return new IlExpression(new CilInstruction(CilOpCodes.Ldsfld, MemberReferences.GetOperand(field)), [], null, rules.GetInitializedClass(field), load);
		}
		Term container = address.Arguments[0];
		rules.CheckRead(field, GetReceiverType(field, container));
		CilInstruction instruction = new(CilOpCodes.Ldfld, MemberReferences.GetOperand(field));
		return field.Owner.Kind is ManagedTypeKind.Reference
			? new IlExpression(instruction, [builder.BuildReference(container, field.Owner)], container, null, load)
			: new IlExpression(instruction, [BuildStructure(container, out _)], null, null, load);
	}

	/// <summary>
	/// Writes a field.
	/// </summary>
	public IlExpression BuildStore(Effect store)
	{
		Term address = store.Arguments[0];
		ManagedField field = GetField(address, store.Type!);
		bool isInitializer = IsBeforeConstructorCall(store);
		if (!isInitializer && rules.FindAccessor(field, true) is { } setter)
		{
			return BuildAccessorCall(setter, field.IsStatic ? null : address.Arguments[0], [builder.Build(store.Arguments[1], field.Type)], null, store);
		}
		if (field.IsStatic)
		{
			rules.CheckWrite(field, null, null);
			CilInstruction staticInstruction = new(CilOpCodes.Stsfld, MemberReferences.GetOperand(field));
			return new IlExpression(staticInstruction, [builder.Build(store.Arguments[1], field.Type)], null, rules.GetInitializedClass(field), null, store);
		}
		Term container = address.Arguments[0];
		rules.CheckWrite(field, container, GetReceiverType(field, container), isInitializer);
		bool isInObject = field.Owner.Kind is ManagedTypeKind.Reference;
		IlExpression target = isInObject ? builder.BuildReference(container, field.Owner) : BuildAddress(container, true);
		CilInstruction instruction = new(CilOpCodes.Stfld, MemberReferences.GetOperand(field));
		return new IlExpression(instruction, [target, builder.Build(store.Arguments[1], field.Type)], isInObject ? container : null, null, null, store);
	}

	/// <summary>
	/// Uses a property in place of its field. The native compiler has put the accessor into the method.
	/// </summary>
	/// <param name="accessor">The accessor.</param>
	/// <param name="container">The object, the address of the structure, or null for a static property.</param>
	/// <param name="arguments">The value to store, if there is one.</param>
	/// <param name="load">The value that is read, or null.</param>
	/// <param name="effects">The store, if there is one.</param>
	private IlExpression BuildAccessorCall(ManagedMethod accessor, Term? container, ImmutableArray<IlExpression> arguments, Term? load, params ImmutableArray<Effect> effects)
	{
		bool isInObject = container is not null && accessor.Owner.Kind is ManagedTypeKind.Reference;
		rules.CheckCall(accessor, container is null ? null : isInObject ? builder.GetStaticType(container) ?? accessor.Owner : accessor.Owner);
		CilOpCode opCode = isInObject ? rules.GetCallInstruction(accessor, container) : CilOpCodes.Call;
		if (container is not null)
		{
			arguments = arguments.Insert(0, isInObject ? builder.BuildReference(container, accessor.Owner) : BuildAddress(container, !effects.IsEmpty));
		}
		InlinedCall instruction = new(opCode, MemberReferences.GetOperand(accessor));
		return new IlExpression(instruction, arguments, opCode == CilOpCodes.Callvirt ? container : null, rules.GetInitializedClass(accessor), load, effects);
	}

	/// <summary>
	/// Whether a store happens before a constructor calls the one of its base type. Then it comes from the place where the field or the
	/// property is declared, and the C# compiler stores to the field itself.
	/// </summary>
	private bool IsBeforeConstructorCall(Effect store)
	{
		if (!rules.IsInConstructor)
		{
			return false;
		}
		ImmutableArray<Effect> effects = builder.Timeline.Effects;
		return effects.Skip(effects.IndexOf(store) + 1).Any(rules.IsConstructorChain);
	}

	/// <summary>
	/// Gets a structure that a field holds, to read a part of it: its address, or the value if a property returns it.
	/// </summary>
	/// <param name="address">The address of the structure.</param>
	/// <param name="isValue">Whether the expression yields the value and not the address.</param>
	private IlExpression BuildStructure(Term address, out bool isValue)
	{
		isValue = false;
		if (address is not { Kind: TermKind.FieldAddress, Tag: ManagedField field })
		{
			return BuildAddress(address, false);
		}
		Term? container = field.IsStatic ? null : address.Arguments[0];
		if (rules.FindAccessor(field, false) is { } getter)
		{
			isValue = true;
			return BuildAccessorCall(getter, container, [], null);
		}
		if (container is null || field.Owner.Kind is ManagedTypeKind.Reference)
		{
			return BuildAddress(address, false);
		}
		rules.CheckRead(field, field.Owner);
		IlExpression outer = BuildStructure(container, out isValue);
		return new IlExpression(new CilInstruction(isValue ? CilOpCodes.Ldfld : CilOpCodes.Ldflda, MemberReferences.GetOperand(field)), [outer], null, null, null);
	}

	/// <summary>
	/// Gets the address of a field that holds a structure, of which only a part is used.
	/// </summary>
	private IlExpression BuildAddress(Term address, bool isWritten)
	{
		if (address.Kind is not TermKind.FieldAddress)
		{
			throw new StubException(address.Kind is TermKind.ElementAddress ? StubReason.ArrayAccess : StubReason.ByReference, address.Kind.ToString());
		}
		ManagedField field = (ManagedField)address.Tag!;
		Term? container = field.IsStatic ? null : address.Arguments[0];
		ManagedType? receiver = container is null ? null : GetReceiverType(field, container);
		if (isWritten)
		{
			rules.CheckWrite(field, container, receiver);
		}
		else
		{
			rules.CheckRead(field, receiver);
		}
		if (container is null)
		{
			return new IlExpression(new CilInstruction(CilOpCodes.Ldsflda, MemberReferences.GetOperand(field)), [], null, rules.GetInitializedClass(field), null);
		}
		CilInstruction instruction = new(CilOpCodes.Ldflda, MemberReferences.GetOperand(field));
		return field.Owner.Kind is ManagedTypeKind.Reference
			? new IlExpression(instruction, [builder.BuildReference(container, field.Owner)], container, null, null)
			: new IlExpression(instruction, [BuildAddress(container, isWritten)], null, null, null);
	}

	private ManagedType GetReceiverType(ManagedField field, Term container)
	{
		return field.Owner.Kind is ManagedTypeKind.Reference ? builder.GetStaticType(container) ?? field.Owner : field.Owner;
	}

	/// <summary>
	/// The field at an address.
	/// </summary>
	/// <param name="address">The address of a leaf.</param>
	/// <param name="type">The type as which the location is used.</param>
	private static ManagedField GetField(Term address, ManagedType type)
	{
		if (address.Kind is not TermKind.FieldAddress)
		{
			throw new StubException(address.Kind is TermKind.ElementAddress ? StubReason.ArrayAccess : StubReason.ByReference, address.Kind.ToString());
		}
		ManagedField field = (ManagedField)address.Tag!;
		return field.Type == type
			? field
			: throw new StubException(StubReason.NotExpressible, $"{field} as {type}");
	}
}
