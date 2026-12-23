using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// The instructions that read and write the location behind a by-reference.
/// </summary>
internal static class IndirectInstructions
{
	/// <summary>
	/// The instruction that reads a location, as C# compilers choose it.
	/// </summary>
	/// <param name="type">The type of the location.</param>
	public static CilInstruction CreateLoad(ManagedType type)
	{
		return type.Kind switch
		{
			ManagedTypeKind.Integer when ExpressionBuilder.IsNativeInteger(type) => new CilInstruction(CilOpCodes.Ldind_I),
			ManagedTypeKind.Integer => new CilInstruction((type.Width, type.IsSigned) switch
			{
				(8, true) => CilOpCodes.Ldind_I1,
				(8, false) => CilOpCodes.Ldind_U1,
				(16, true) => CilOpCodes.Ldind_I2,
				(16, false) => CilOpCodes.Ldind_U2,
				(32, true) => CilOpCodes.Ldind_I4,
				(32, false) => CilOpCodes.Ldind_U4,
				_ => CilOpCodes.Ldind_I8,
			}),
			ManagedTypeKind.Float => new CilInstruction(type.Width == 32 ? CilOpCodes.Ldind_R4 : CilOpCodes.Ldind_R8),
			ManagedTypeKind.Reference when type.Parameter is null => new CilInstruction(CilOpCodes.Ldind_Ref),
			_ => new CilInstruction(CilOpCodes.Ldobj, type.Signature.ToTypeDefOrRef()),
		};
	}

	/// <summary>
	/// The instruction that writes a location.
	/// </summary>
	/// <inheritdoc cref="CreateLoad"/>
	public static CilInstruction CreateStore(ManagedType type)
	{
		return type.Kind switch
		{
			ManagedTypeKind.Integer when ExpressionBuilder.IsNativeInteger(type) => new CilInstruction(CilOpCodes.Stind_I),
			ManagedTypeKind.Integer => new CilInstruction(type.Width switch
			{
				8 => CilOpCodes.Stind_I1,
				16 => CilOpCodes.Stind_I2,
				32 => CilOpCodes.Stind_I4,
				_ => CilOpCodes.Stind_I8,
			}),
			ManagedTypeKind.Float => new CilInstruction(type.Width == 32 ? CilOpCodes.Stind_R4 : CilOpCodes.Stind_R8),
			ManagedTypeKind.Reference when type.Parameter is null => new CilInstruction(CilOpCodes.Stind_Ref),
			_ => new CilInstruction(CilOpCodes.Stobj, type.Signature.ToTypeDefOrRef()),
		};
	}
}
