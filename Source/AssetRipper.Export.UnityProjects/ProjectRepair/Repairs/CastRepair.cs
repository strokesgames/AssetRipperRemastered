using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Casts a value to the type of the place where it is stored or returned, or makes a cast possible that C# refuses.
/// </summary>
/// <remarks>
/// IL can store any object in a variable, and it can ask if an object is of a class that it can never be. C# wants a cast for the first,
/// and refuses the second unless the object goes through <see cref="object"/>.
/// </remarks>
internal sealed class CastRepair : IScriptRepair
{
	public string Name => "Cast";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code)
	{
		return code is "CS0029" or "CS0030" or "CS0037" or "CS0039" or "CS0266" or "CS8121";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (path.Count == 0)
		{
			return null;
		}
		return place.Message.Code switch
		{
			"CS0030" or "CS0039" or "CS8121" => GoThroughObject(path),
			_ => CastValue(place, path),
		};
	}

	private static RepairChange? CastValue(RepairPlace place, IReadOnlyList<AstNode> path)
	{
		if (ExpectedTypes.Find(path[0]) is not { } found || !place.IsStartOf(found.Value) || !TypeCasts.TryCast(found.Value, found.Type, place.Message.Code is "CS0266"))
		{
			return null;
		}
		return new RepairChange(RepairEffect.SameCode, $"A value is cast to {found.Type.Name}, which is what the code stores or returns.", RepairNodes.GetEntities(path[0]));
	}

	/// <summary>
	/// The object is the same, whatever C# knows about it. Only a value that is not an object would be put into one.
	/// </summary>
	private static RepairChange? GoThroughObject(IReadOnlyList<AstNode> path)
	{
		AstNode? cast = path.TakeWhile(node => node is not (Statement or EntityDeclaration)).FirstOrDefault(node => GetCast(node) is not null);
		if (cast is null || GetCast(cast) is not { } found || !TypeNames.IsObject(TypeCasts.GetType(found.Value)) || TypeCasts.GetType(found.Value).IsKnownType(KnownTypeCode.Object))
		{
			return null;
		}
		IReadOnlyList<IEntity> entities = RepairNodes.GetEntities(cast);
		AstNode around = (AstNode?)RepairNodes.GetDeclaration(cast) ?? cast;
		// The compiler only warns about "x is T" if it thinks that this is never true, and then it leaves the question out.
		foreach (AstNode other in around.DescendantsAndSelf.Where(node => node != cast && node is IsExpression).ToList())
		{
			if (GetCast(other) is { } question && TypeCasts.AreUnrelated(TypeCasts.GetType(question.Value), question.Type))
			{
				RepairNodes.Wrap(question.Value, TypeCasts.CastToObject);
			}
		}
		RepairNodes.Wrap(found.Value, TypeCasts.CastToObject);
		return new RepairChange(RepairEffect.SameCode, "An object is cast to object first, because C# does not allow a direct cast between the two types.", entities);
	}

	/// <summary>
	/// The value of a cast or of a question for a type, and this type.
	/// </summary>
	private static (Expression Value, IType Type)? GetCast(AstNode node)
	{
		return node switch
		{
			CastExpression cast => (cast.Expression, cast.Type.GetResolveResult().Type),
			AsExpression conversion => (conversion.Expression, conversion.Type.GetResolveResult().Type),
			IsExpression question => (question.Expression, question.Type.GetResolveResult().Type),
			_ => null,
		};
	}
}
