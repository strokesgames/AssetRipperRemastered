using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// A repair that does what a test says.
/// </summary>
/// <param name="name">Its name in the report.</param>
/// <param name="level">How much it changes.</param>
/// <param name="code">The code of the error that it handles, or null for all.</param>
/// <param name="action">Changes the script, or gives null.</param>
internal sealed class FakeRepair(string name, RepairLevel level, string? code, Func<RepairPlace, RepairChange?> action) : IScriptRepair
{
	public string Name { get; } = name;

	public RepairLevel Level { get; } = level;

	/// <summary>
	/// How often it changed something.
	/// </summary>
	public int Uses { get; private set; }

	public bool Handles(string errorCode) => code is null || code == errorCode;

	public RepairChange? TryRepair(RepairPlace place)
	{
		RepairChange? change = action.Invoke(place);
		Uses += change is null ? 0 : 1;
		return change;
	}

	/// <summary>
	/// A repair that replaces the statement with the error by a call.
	/// </summary>
	public static FakeRepair Call(string name, string code, string method, RepairLevel level = RepairLevel.Spelling)
	{
		return new FakeRepair(name, level, code, place =>
		{
			if (place.Node.AncestorsAndSelf.OfType<Statement>().FirstOrDefault(s => s is not BlockStatement) is not { } statement)
			{
				return null;
			}
			statement.ReplaceWith(new ExpressionStatement(new InvocationExpression(new IdentifierExpression(method))));
			return new RepairChange(RepairEffect.SameCode, $"{method} is called.", []);
		});
	}

	/// <summary>
	/// A repair that adds an alias to the file.
	/// </summary>
	public static FakeRepair Alias(string name, string code, string alias, string type = "System.Int32")
	{
		return new FakeRepair(name, RepairLevel.Spelling, code, place =>
		{
			if (place.Script.Tree.Children.OfType<UsingAliasDeclaration>().Any(a => a.Alias == alias))
			{
				return null;
			}
			place.Script.Tree.Members.InsertAfter(place.Script.Tree.Members.LastOrDefault(m => m is UsingDeclaration), new UsingAliasDeclaration(alias, type));
			return new RepairChange(RepairEffect.SameCode, $"{alias} is an alias.", []);
		});
	}

	/// <summary>
	/// A repair of a type that adds a method to it.
	/// </summary>
	public static FakeRepair NewMethod(string name, string code, string method)
	{
		return new FakeRepair(name, RepairLevel.Declaration, code, place =>
		{
			if (place.Node.AncestorsAndSelf.OfType<TypeDeclaration>().FirstOrDefault() is not { } type)
			{
				return null;
			}
			MethodDeclaration declaration = new() { Name = method, ReturnType = new PrimitiveType("void"), Body = new BlockStatement() };
			type.Members.Add(declaration);
			return new RepairChange(RepairEffect.AddsMember, $"{method} was added.", [(IEntity)type.GetSymbol()!]);
		});
	}

	/// <summary>
	/// The repair that every list has at its end: the body of the method is empty.
	/// </summary>
	public static FakeRepair EmptyBody()
	{
		return new FakeRepair("EmptyBody", RepairLevel.Body, null, place =>
		{
			// A function inside of a method belongs to that method.
			EntityDeclaration? declaration = place.Node.AncestorsAndSelf.OfType<EntityDeclaration>().FirstOrDefault(d => d.Parent is not LocalFunctionDeclarationStatement);
			if (declaration?.GetSymbol() is not IMethod member || declaration.Children.OfType<BlockStatement>().FirstOrDefault() is not { } body || !place.Node.AncestorsAndSelf.Contains(body))
			{
				return null;
			}
			body.ReplaceWith(new BlockStatement([new ThrowStatement(new NullReferenceExpression())]));
			return new RepairChange(RepairEffect.EmptiesBody, "The body was replaced by an empty one.", [member]);
		});
	}
}
