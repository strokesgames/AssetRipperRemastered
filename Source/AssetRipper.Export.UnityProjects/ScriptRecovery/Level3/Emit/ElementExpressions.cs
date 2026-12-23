using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Reads and writes array elements, and reads the values in boxes.
/// </summary>
internal sealed class ElementExpressions
{
	private readonly ManagedModel model;
	private readonly ExpressionBuilder builder;
	private readonly EmissionRules rules;

	public ElementExpressions(ManagedModel model, ExpressionBuilder builder, EmissionRules rules)
	{
		this.model = model;
		this.builder = builder;
		this.rules = rules;
	}

	/// <summary>
	/// Reads the length of an array.
	/// </summary>
	public IlExpression BuildLength(Term length)
	{
		Term array = length.Arguments[0];
		return new IlExpression(new CilInstruction(CilOpCodes.Ldlen), [builder.BuildReference(array, null)], array, null, null).Then(CilOpCodes.Conv_I4);
	}

	/// <summary>
	/// Reads a whole array element or the whole value in a box.
	/// </summary>
	/// <param name="address">The address of the location.</param>
	/// <param name="type">The type of the location.</param>
	/// <param name="loads">The loads of its parts.</param>
	/// <returns>The expression, or null if the address is that of something else.</returns>
	public IlExpression? TryBuildLoad(Term address, ManagedType type, ImmutableArray<Term> loads)
	{
		if (address.Kind is not (TermKind.ElementAddress or TermKind.BoxedValueAddress))
		{
			return null;
		}
		CheckType(address, type);
		return address.Kind is TermKind.ElementAddress
			? BuildAccess(address, GetLoadInstruction(type), null, null, loads)
			: BuildUnboxing(address, CilOpCodes.Unbox_Any, loads);
	}

	/// <summary>
	/// Writes a whole array element.
	/// </summary>
	/// <param name="store">The stores to its parts.</param>
	/// <param name="effects">The same stores as effects.</param>
	/// <returns>The expression, or null if the stores write something else.</returns>
	public IlExpression? TryBuildStore(StoreGroup store, ImmutableArray<Effect> effects)
	{
		Term address = store.Address;
		if (address.Kind is not TermKind.ElementAddress)
		{
			return null;
		}
		CheckType(address, store.Type);
		Term? checkedReference = store.Type is { Kind: ManagedTypeKind.Reference, IsExact: false, Parameter: null } ? store.Value : null;
		return BuildAccess(address, GetStoreInstruction(store.Type), builder.Build(store.Value, store.Type), checkedReference, [], effects);
	}

	/// <summary>
	/// Gets the address of an array element or of the value in a box, of which only a part is used.
	/// </summary>
	/// <param name="address">The address.</param>
	/// <param name="isWritten">Whether something is stored there, which C# cannot do in a box.</param>
	/// <returns>The expression, or null if the address is something else.</returns>
	public IlExpression? TryBuildAddress(Term address, bool isWritten)
	{
		return address.Kind switch
		{
			TermKind.ElementAddress => BuildAccess(address, new CilInstruction(CilOpCodes.Ldelema, ((ManagedType)address.Tag!).Signature.ToTypeDefOrRef()), null, null, []),
			TermKind.BoxedValueAddress when !isWritten => BuildUnboxing(address, CilOpCodes.Unbox, []),
			_ => null,
		};
	}

	/// <summary>
	/// Uses an array element: checks the array for null and the index, and does what the instruction says.
	/// </summary>
	/// <param name="address">The address of the element.</param>
	/// <param name="instruction">The instruction.</param>
	/// <param name="value">The value that is stored, or null.</param>
	/// <param name="checkedReference">The object that is stored, if its type has to be checked, or null.</param>
	/// <param name="loads">The loads that read the element, or parts of it.</param>
	/// <param name="effects">What the instruction does besides that.</param>
	private IlExpression BuildAccess(Term address, CilInstruction instruction, IlExpression? value, Term? checkedReference, ImmutableArray<Term> loads, params ImmutableArray<Effect> effects)
	{
		Term array = address.Arguments[0];
		Term index = address.Arguments[1];
		ManagedType elementType = (ManagedType)address.Tag!;
		ManagedType arrayType = model.GetArrayType(elementType);
		if (builder.GetStaticType(array, arrayType) != arrayType)
		{
			throw new StubException(StubReason.ArrayAccess, "type of the array");
		}
		ImmutableArray<IlExpression>.Builder operands = ImmutableArray.CreateBuilder<IlExpression>();
		operands.Add(builder.BuildReference(array, arrayType));
		operands.Add(builder.Integers.Build(index, 32, true, true));
		if (value is not null)
		{
			operands.Add(value);
		}
		Guard guard = Guard.ForIndex(builder.Terms, array, index);
		ImmutableArray<Guard> guards = checkedReference is null ? [guard] : [Guard.ForElement(builder.Terms, array, checkedReference), guard];
		return new IlExpression(instruction, operands.ToImmutable(), array, guards, loads, effects);
	}

	/// <summary>
	/// Reads the value in a box or gets its address: checks the box for null and its type.
	/// </summary>
	private IlExpression BuildUnboxing(Term address, CilOpCode opCode, ImmutableArray<Term> loads)
	{
		Term box = address.Arguments[0];
		ManagedType type = (ManagedType)address.Tag!;
		rules.CheckVariable(type);
		return new IlExpression(new CilInstruction(opCode, type.Signature.ToTypeDefOrRef()), [builder.BuildReference(box, null)], box, [Guard.ForUnboxing(builder.Terms, box, type)], loads);
	}

	private static void CheckType(Term address, ManagedType type)
	{
		if (address.Tag != type)
		{
			throw new StubException(StubReason.NotExpressible, $"{address.Tag} as {type}");
		}
	}

	private static CilInstruction GetLoadInstruction(ManagedType type)
	{
		return type.Kind switch
		{
			ManagedTypeKind.Reference when type.Parameter is null => new CilInstruction(CilOpCodes.Ldelem_Ref),
			ManagedTypeKind.Float => new CilInstruction(type.Width == 32 ? CilOpCodes.Ldelem_R4 : CilOpCodes.Ldelem_R8),
			ManagedTypeKind.Integer when ExpressionBuilder.IsNativeInteger(type) => new CilInstruction(CilOpCodes.Ldelem_I),
			ManagedTypeKind.Integer => new CilInstruction((type.Width, type.IsSigned) switch
			{
				(8, true) => CilOpCodes.Ldelem_I1,
				(8, false) => CilOpCodes.Ldelem_U1,
				(16, true) => CilOpCodes.Ldelem_I2,
				(16, false) => CilOpCodes.Ldelem_U2,
				(32, true) => CilOpCodes.Ldelem_I4,
				(32, false) => CilOpCodes.Ldelem_U4,
				_ => CilOpCodes.Ldelem_I8,
			}),
			ManagedTypeKind.Struct or ManagedTypeKind.Reference => new CilInstruction(CilOpCodes.Ldelem, type.Signature.ToTypeDefOrRef()),
			_ => throw new StubException(StubReason.ArrayAccess, type.ToString()),
		};
	}

	private static CilInstruction GetStoreInstruction(ManagedType type)
	{
		return type.Kind switch
		{
			ManagedTypeKind.Reference when type.Parameter is null => new CilInstruction(CilOpCodes.Stelem_Ref),
			ManagedTypeKind.Float => new CilInstruction(type.Width == 32 ? CilOpCodes.Stelem_R4 : CilOpCodes.Stelem_R8),
			ManagedTypeKind.Integer when ExpressionBuilder.IsNativeInteger(type) => new CilInstruction(CilOpCodes.Stelem_I),
			ManagedTypeKind.Integer => new CilInstruction(type.Width switch
			{
				8 => CilOpCodes.Stelem_I1,
				16 => CilOpCodes.Stelem_I2,
				32 => CilOpCodes.Stelem_I4,
				_ => CilOpCodes.Stelem_I8,
			}),
			ManagedTypeKind.Struct or ManagedTypeKind.Reference => new CilInstruction(CilOpCodes.Stelem, type.Signature.ToTypeDefOrRef()),
			_ => throw new StubException(StubReason.ArrayAccess, type.ToString()),
		};
	}
}
