using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Disassembler;
using ICSharpCode.Decompiler.IL;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Finds the value of a variable that the decompiler has lost.
/// </summary>
/// <remarks>
/// The game makes a structure in a variable, stores it in an array and uses it again later. The decompiler writes the array with
/// <c>new[] { new Input { Name = "Left" } }</c> and forgets the variable, so the code after it reads one that was never set. With the default
/// value it would compile, but the name would be gone. The value is still there in the array.
/// </remarks>
internal static class LostValues
{
	/// <summary>
	/// Whether the code reads a variable that nothing ever sets. A variable that starts with zeros is not lost, and the decompiler writes
	/// its value.
	/// </summary>
	public static bool IsLost(ILVariable variable)
	{
		return !variable.UsesInitialValue && variable.StoreInstructions.Count == 0 && variable.AddressCount == 0;
	}

	/// <summary>
	/// Finds the value.
	/// </summary>
	/// <param name="variable">The variable.</param>
	/// <param name="member">The method or constructor with the variable.</param>
	/// <returns>
	/// The value in the array, or null if the variable still has it, if it is not certain or if it must not be written a second time.
	/// </returns>
	public static Expression? Find(ILVariable variable, EntityDeclaration member)
	{
		if (variable.Index is not { } index || variable.Type.Kind is not TypeKind.Struct || member.GetSymbol() is not IMethod method)
		{
			return null;
		}
		HashSet<int> offsets = GetAddressOffsets(method, index);
		if (offsets.Count == 0)
		{
			return null;
		}
		// If the variable is used for two structures, nobody knows which one is meant.
		return GetCode(member, method).SelectMany(code => code.DescendantsAndSelf).OfType<ObjectCreateExpression>()
			.Where(creation => creation.Parent is not (VariableInitializer or AssignmentExpression) && variable.Type.Equals(creation.GetResolveResult().Type) && creation.Annotations.OfType<ILInstruction>().Any(instruction => IsMadeAt(instruction, offsets)))
			.ToList() is [{ } value] && value.DescendantsAndSelf.OfType<Expression>().All(IsConstant) ? value : null;
	}

	/// <summary>
	/// The code that comes from a method. The first statements of a constructor can be at the fields.
	/// </summary>
	private static IEnumerable<AstNode> GetCode(EntityDeclaration member, IMethod method)
	{
		yield return member;
		if (method is { IsConstructor: true, DeclaringTypeDefinition: { } type } && member.Parent is TypeDeclaration declaration
			&& type.Methods.Count(other => other.IsConstructor && other.IsStatic == method.IsStatic) == 1)
		{
			foreach (EntityDeclaration field in declaration.Members.Where(other => other is FieldDeclaration or PropertyDeclaration && (other.GetSymbol() as IMember)?.IsStatic == method.IsStatic))
			{
				yield return field;
			}
		}
	}

	private static bool IsMadeAt(ILInstruction instruction, HashSet<int> offsets)
	{
		return instruction.Descendants.Prepend(instruction).SelectMany(part => part.ILRanges).Any(range => offsets.Any(range.Contains));
	}

	/// <summary>
	/// Where a method takes the address of a variable, as it does to set the fields of a structure.
	/// </summary>
	private static HashSet<int> GetAddressOffsets(IMethod method, int index)
	{
		HashSet<int> offsets = [];
		if (method.MetadataToken.IsNil || (method.ParentModule as MetadataModule)?.MetadataFile is not { } file)
		{
			return offsets;
		}
		int address = file.Metadata.GetMethodDefinition((MethodDefinitionHandle)method.MetadataToken).RelativeVirtualAddress;
		if (address == 0)
		{
			return offsets;
		}
		BlobReader reader = file.GetMethodBody(address).GetILReader();
		while (reader.RemainingBytes > 0)
		{
			int offset = reader.Offset;
			ILOpCode code = reader.DecodeOpCode();
			int? local = code switch
			{
				ILOpCode.Ldloca_s => reader.ReadByte(),
				ILOpCode.Ldloca => reader.ReadUInt16(),
				_ => null,
			};
			if (local is null)
			{
				reader.SkipOperand(code);
			}
			else if (local == index)
			{
				offsets.Add(offset);
			}
		}
		return offsets;
	}

	/// <summary>
	/// Whether an expression has the same value wherever it is.
	/// </summary>
	private static bool IsConstant(Expression expression)
	{
		return expression switch
		{
			ObjectCreateExpression creation => creation.Arguments.Count == 0 && creation.GetResolveResult().Type.Kind is TypeKind.Struct,
			ArrayInitializerExpression or NamedExpression or PrimitiveExpression or NullReferenceExpression or DefaultValueExpression or TypeReferenceExpression or CastExpression or ParenthesizedExpression => true,
			UnaryOperatorExpression operation => operation.Operator is UnaryOperatorType.Minus or UnaryOperatorType.Plus,
			MemberReferenceExpression member => member.GetResolveResult() is MemberResolveResult { IsCompileTimeConstant: true },
			_ => false,
		};
	}
}
