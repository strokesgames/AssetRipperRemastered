using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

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
			: new IlExpression(instruction, [BuildAddress(container, false)], null, null, load);
	}

	/// <summary>
	/// Writes a field.
	/// </summary>
	public IlExpression BuildStore(Effect store)
	{
		Term address = store.Arguments[0];
		ManagedField field = GetField(address, store.Type!);
		if (field.IsStatic)
		{
			rules.CheckWrite(field, null, null);
			CilInstruction staticInstruction = new(CilOpCodes.Stsfld, MemberReferences.GetOperand(field));
			return new IlExpression(staticInstruction, [builder.Build(store.Arguments[1], field.Type)], null, rules.GetInitializedClass(field), null, store);
		}
		Term container = address.Arguments[0];
		rules.CheckWrite(field, container, GetReceiverType(field, container));
		bool isInObject = field.Owner.Kind is ManagedTypeKind.Reference;
		IlExpression target = isInObject ? builder.BuildReference(container, field.Owner) : BuildAddress(container, true);
		CilInstruction instruction = new(CilOpCodes.Stfld, MemberReferences.GetOperand(field));
		return new IlExpression(instruction, [target, builder.Build(store.Arguments[1], field.Type)], isInObject ? container : null, null, null, store);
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
