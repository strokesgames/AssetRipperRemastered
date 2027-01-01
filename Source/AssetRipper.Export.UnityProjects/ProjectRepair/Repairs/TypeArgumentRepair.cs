using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes the type arguments of a call: <c>Copy&lt;Knob&gt;(part)</c> and not <c>Copy(part)</c>.
/// </summary>
/// <remarks>
/// The compiler finds them itself from the types of the arguments. If the recovered code passes an object of a less exact type, it finds
/// others than the game has, and then the result has the wrong type too. With the right ones, <see cref="ArgumentCastRepair"/> does the rest.
/// </remarks>
internal sealed class TypeArgumentRepair : IScriptRepair
{
	public string Name => "TypeArgument";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code)
	{
		return code is "CS0029" or "CS0266" or "CS0310" or "CS0311" or "CS0411" or "CS0453" or "CS1503";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		// The message is about the result of the call, about one of its arguments or about the method itself.
		foreach (InvocationExpression call in place.GetPath().TakeWhile(node => node is not (Statement or EntityDeclaration)).OfType<InvocationExpression>())
		{
			if (call.GetSymbol() is not IMethod { TypeArguments: { Count: > 0 } arguments } method || !arguments.All(TypeNames.CanName))
			{
				continue;
			}
			AstNodeCollection<AstType>? written = call.Target switch
			{
				MemberReferenceExpression target => target.TypeArguments,
				IdentifierExpression target => target.TypeArguments,
				_ => null,
			};
			if (written is not { Count: 0 })
			{
				continue;
			}
			written.AddRange(arguments.Select(TypeNames.Create));
			return new RepairChange(RepairEffect.SameCode, $"The call of {method.Name} says its type arguments.", RepairNodes.GetEntities(call));
		}
		return null;
	}
}
