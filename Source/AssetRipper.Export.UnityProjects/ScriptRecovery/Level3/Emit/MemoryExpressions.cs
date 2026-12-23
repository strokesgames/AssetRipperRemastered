using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Reads and writes fields and the locations behind by-references, and takes their addresses.
/// </summary>
internal sealed class MemoryExpressions
{
	private readonly ExpressionBuilder builder;
	private readonly EmissionRules rules;
	private readonly ElementExpressions elements;

	public MemoryExpressions(ExpressionBuilder builder, EmissionRules rules, ElementExpressions elements)
	{
		this.elements = elements;
		this.builder = builder;
		this.rules = rules;
	}

	/// <summary>
	/// Reads the location of a load.
	/// </summary>
	public IlExpression BuildLoad(Term load)
	{
		return BuildLoad(load.Arguments[1], (ManagedType)load.Tag!, [load]);
	}

	/// <summary>
	/// Reads a location, which can be a structure.
	/// </summary>
	/// <param name="address">The address of the location.</param>
	/// <param name="type">The type of the location.</param>
	/// <param name="loads">The loads of its parts.</param>
	public IlExpression BuildLoad(Term address, ManagedType type, ImmutableArray<Term> loads)
	{
		if (elements.TryBuildLoad(address, type, loads) is { } element)
		{
			return element;
		}
		if (IsByReference(address))
		{
			return new IlExpression(IndirectInstructions.CreateLoad(type), [BuildAddress(address, type, false)], null, null, loads);
		}
		if (address.Kind is TermKind.VariableAddress && address.Tag == type)
		{
			return new IlExpression(builder.GetVariable(address).Load(), [], null, null, loads);
		}
		ManagedField field = GetField(address, type);
		if (rules.FindAccessor(field, false) is { } getter)
		{
			return BuildAccessorCall(getter, field.IsStatic ? null : address.Arguments[0], [], loads);
		}
		if (field.IsStatic)
		{
			rules.CheckRead(field, null);
			return new IlExpression(new CilInstruction(CilOpCodes.Ldsfld, MemberReferences.GetOperand(field)), [], null, rules.GetInitializedClass(field), loads);
		}
		Term container = address.Arguments[0];
		rules.CheckRead(field, GetReceiverType(field, container));
		CilInstruction instruction = new(CilOpCodes.Ldfld, MemberReferences.GetOperand(field));
		return field.Owner.Kind is ManagedTypeKind.Reference
			? new IlExpression(instruction, [builder.BuildReference(container, field.Owner)], container, null, loads)
			: new IlExpression(instruction, [BuildStructure(container, out _)], null, null, loads);
	}

	/// <summary>
	/// Writes a location, which can be a structure.
	/// </summary>
	public IlExpression BuildStore(StoreGroup store)
	{
		Term address = store.Address;
		ImmutableArray<Effect> effects = builder.Timeline.Effects[store.First..(store.Last + 1)];
		if (elements.TryBuildStore(store, effects) is { } element)
		{
			return element;
		}
		if (IsByReference(address))
		{
			return new IlExpression(IndirectInstructions.CreateStore(store.Type), [BuildAddress(address, store.Type, true), builder.Build(store.Value, store.Type)], null, null, null, effects);
		}
		if (address.Kind is TermKind.VariableAddress && address.Tag == store.Type)
		{
			return new IlExpression(builder.GetVariable(address).Store(), [builder.Build(store.Value, store.Type)], null, null, null, effects);
		}
		ManagedField field = GetField(address, store.Type);
		bool isInitializer = !builder.IsConstructed && IsBeforeConstructorCall(effects[^1]);
		if (!isInitializer && rules.FindAccessor(field, true) is { } setter)
		{
			return BuildAccessorCall(setter, field.IsStatic ? null : address.Arguments[0], [builder.Build(store.Value, field.Type)], [], effects);
		}
		if (field.IsStatic)
		{
			rules.CheckWrite(field, null, null);
			CilInstruction staticInstruction = new(CilOpCodes.Stsfld, MemberReferences.GetOperand(field));
			return new IlExpression(staticInstruction, [builder.Build(store.Value, field.Type)], null, rules.GetInitializedClass(field), null, effects);
		}
		Term container = address.Arguments[0];
		rules.CheckWrite(field, container, GetReceiverType(field, container), isInitializer);
		bool isInObject = field.Owner.Kind is ManagedTypeKind.Reference;
		IlExpression target = isInObject ? builder.BuildReference(container, field.Owner) : BuildAddress(container, field.Owner, true);
		CilInstruction instruction = new(CilOpCodes.Stfld, MemberReferences.GetOperand(field));
		return new IlExpression(instruction, [target, builder.Build(store.Value, field.Type)], isInObject ? container : null, null, null, effects);
	}

	/// <summary>
	/// Uses a property in place of its field. The native compiler has put the accessor into the method.
	/// </summary>
	/// <param name="accessor">The accessor.</param>
	/// <param name="container">The object, the address of the structure, or null for a static property.</param>
	/// <param name="arguments">The value to store, if there is one.</param>
	/// <param name="loads">The value that is read, or its parts.</param>
	/// <param name="effects">The stores, if there are any.</param>
	private IlExpression BuildAccessorCall(ManagedMethod accessor, Term? container, ImmutableArray<IlExpression> arguments, ImmutableArray<Term> loads, params ImmutableArray<Effect> effects)
	{
		bool isInObject = container is not null && accessor.Owner.Kind is ManagedTypeKind.Reference;
		rules.CheckCall(accessor, container is null ? null : isInObject ? builder.GetStaticType(container, accessor.Owner) ?? accessor.Owner : accessor.Owner);
		CilOpCode opCode = isInObject ? rules.GetCallInstruction(accessor, container) : CilOpCodes.Call;
		if (container is not null)
		{
			arguments = arguments.Insert(0, isInObject ? builder.BuildReference(container, accessor.Owner) : BuildAddress(container, accessor.Owner, !effects.IsEmpty));
		}
		InlinedCall instruction = new(opCode, MemberReferences.GetOperand(accessor));
		return new IlExpression(instruction, arguments, opCode == CilOpCodes.Callvirt ? container : null, rules.GetInitializedClass(accessor), loads, effects);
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
			return BuildAddress(address, address.Type?.ElementType ?? (ManagedType)address.Tag!, false);
		}
		Term? container = field.IsStatic ? null : address.Arguments[0];
		if (rules.FindAccessor(field, false) is { } getter)
		{
			isValue = true;
			return BuildAccessorCall(getter, container, [], []);
		}
		if (container is null || field.Owner.Kind is ManagedTypeKind.Reference)
		{
			return BuildAddress(address, field.Type, false);
		}
		rules.CheckRead(field, field.Owner);
		IlExpression outer = BuildStructure(container, out isValue);
		return new IlExpression(new CilInstruction(isValue ? CilOpCodes.Ldfld : CilOpCodes.Ldflda, MemberReferences.GetOperand(field)), [outer], null, null, null);
	}

	/// <summary>
	/// Gets the address of a location.
	/// </summary>
	/// <param name="address">The address.</param>
	/// <param name="type">The type of the location.</param>
	/// <param name="isWritten">Whether the location or a part of it can be written through the address.</param>
	public IlExpression BuildAddress(Term address, ManagedType type, bool isWritten)
	{
		if (address.Kind is TermKind.IfThenElse)
		{
			return builder.BuildChoice(address, a => BuildAddress(a, type, isWritten));
		}
		if (address.Tag == type && elements.TryBuildAddress(address, isWritten) is { } element)
		{
			return element;
		}
		if (IsByReference(address))
		{
			if (isWritten)
			{
				rules.CheckWrite(address);
			}
			return builder.TryBuildLeaf(address, out IlExpression? leaf, out ManagedType? actual) && actual.ElementType == type
				? leaf
				: throw new StubException(StubReason.NotExpressible, $"{address.Type} as the address of {type}");
		}
		if (address.Kind is TermKind.VariableAddress && address.Tag == type)
		{
			return new IlExpression([], builder.GetVariable(address).LoadAddress());
		}
		ManagedField field = GetField(address, type);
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
			: new IlExpression(instruction, [BuildAddress(container, field.Owner, isWritten)], null, null, null);
	}

	private ManagedType GetReceiverType(ManagedField field, Term container)
	{
		return field.Owner.Kind is ManagedTypeKind.Reference ? builder.GetStaticType(container, field.Owner) ?? field.Owner : field.Owner;
	}

	/// <summary>
	/// Whether an address is a value of its own, such as a <c>ref</c> parameter or <c>this</c> of a structure.
	/// </summary>
	private static bool IsByReference(Term address)
	{
		return address.Type is { Kind: ManagedTypeKind.ByReference };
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
