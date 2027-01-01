using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Disassembler;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes <c>n = (byte)(n + 1)</c> where the decompiler wrote <c>n++</c> for a field that has more bits than a byte.
/// </summary>
/// <remarks>
/// The decompiler recognizes the short form and loses the cast. Then a counter that starts again after 255 never does. The cast is taken from the
/// code of the game, where the conversion stands right in front of the store. Only the comparison of the methods leads to such a place.
/// </remarks>
internal sealed class NarrowedNumberRepair : IScriptRepair
{
	public string Name => "NarrowedNumber";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code) => code is CompilerMessage.NoError;

	public RepairChange? TryRepair(RepairPlace place)
	{
		if (place.GetPath() is not [Expression { Parent: ExpressionStatement } assignment, ..] || GetParts(assignment) is not (Expression target, BinaryOperatorType operation, Expression value)
			|| !CanBeWrittenTwice(target) || target.GetSymbol() is not IField field
			|| RepairNodes.GetEntity(RepairNodes.GetDeclaration(assignment)) is not { } member || GetMethod(member) is not { } method || FindConversion(method, field) is not { } type)
		{
			return null;
		}
		IReadOnlyList<IEntity> entities = RepairNodes.GetEntities(assignment);
		Expression operand = value.Clone();
		BinaryOperatorExpression result = new(target.Clone(), operation, operand is PrimitiveExpression or IdentifierExpression or MemberReferenceExpression ? operand : new ParenthesizedExpression(operand));
		assignment.ReplaceWith(new AssignmentExpression(target.Clone(), AssignmentOperatorType.Assign, new CastExpression(new PrimitiveType(type), new ParenthesizedExpression(result))));
		return new RepairChange(RepairEffect.SameCode, $"The new value of {field.Name} is cut to a {type} again, as in the game.", entities);
	}

	/// <summary>
	/// The variable, the operation and the other operand of <c>x += y</c> or <c>x++</c>, or null.
	/// </summary>
	private static (Expression Target, BinaryOperatorType Operation, Expression Value)? GetParts(Expression expression)
	{
		switch (expression)
		{
			case AssignmentExpression { Operator: not AssignmentOperatorType.Assign, Left: { } left, Right: { } right } assignment
				when AssignmentExpression.GetCorrespondingBinaryOperator(assignment.Operator) is { } operation:
				return (left, operation, right);
			case UnaryOperatorExpression { Expression: { } operand } unary:
				return unary.Operator switch
				{
					UnaryOperatorType.Increment or UnaryOperatorType.PostIncrement => (operand, BinaryOperatorType.Add, new PrimitiveExpression(1)),
					UnaryOperatorType.Decrement or UnaryOperatorType.PostDecrement => (operand, BinaryOperatorType.Subtract, new PrimitiveExpression(1)),
					_ => null,
				};
			default:
				return null;
		}
	}

	/// <summary>
	/// Whether nothing happens if a field is named twice. A method in front of the dot would run twice.
	/// </summary>
	private static bool CanBeWrittenTwice(Expression target)
	{
		return target is IdentifierExpression or MemberReferenceExpression { Target: ThisReferenceExpression or BaseReferenceExpression or TypeReferenceExpression or IdentifierExpression };
	}

	private static IMethod? GetMethod(IEntity member)
	{
		return member as IMethod ?? (member as IProperty)?.Getter;
	}

	/// <summary>
	/// The type that a method converts to before each store in a field, or null if it does not always do the same.
	/// </summary>
	private static string? FindConversion(IMethod method, IField field)
	{
		if (method.ParentModule is not MetadataModule { MetadataFile: { } file } || method.MetadataToken is not { IsNil: false, Kind: HandleKind.MethodDefinition } token)
		{
			return null;
		}
		int address = file.Metadata.GetMethodDefinition((MethodDefinitionHandle)token).RelativeVirtualAddress;
		if (address == 0)
		{
			return null;
		}
		HashSet<string?> found = [];
		ILOpCode last = ILOpCode.Nop;
		BlobReader reader = file.GetMethodBody(address).GetILReader();
		while (reader.RemainingBytes > 0)
		{
			ILOpCode code = reader.DecodeOpCode();
			if (code is ILOpCode.Stfld or ILOpCode.Stsfld)
			{
				if (IsField(file.Metadata, MetadataTokens.EntityHandle(reader.ReadInt32()), field))
				{
					found.Add(GetTypeName(last));
				}
			}
			else
			{
				reader.SkipOperand(code);
			}
			last = code;
		}
		return found.Count == 1 ? found.First() : null;
	}

	private static bool IsField(MetadataReader metadata, EntityHandle handle, IField field)
	{
		return handle.Kind switch
		{
			HandleKind.FieldDefinition => handle == field.MemberDefinition.MetadataToken,
			HandleKind.MemberReference => metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)handle).Name, field.Name),
			_ => false,
		};
	}

	private static string? GetTypeName(ILOpCode conversion)
	{
		return conversion switch
		{
			ILOpCode.Conv_i1 => "sbyte",
			ILOpCode.Conv_u1 => "byte",
			ILOpCode.Conv_i2 => "short",
			ILOpCode.Conv_u2 => "ushort",
			_ => null,
		};
	}
}
