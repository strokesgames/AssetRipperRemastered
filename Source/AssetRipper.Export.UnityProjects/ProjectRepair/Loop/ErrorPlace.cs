using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// An error together with its node in the syntax tree.
/// </summary>
/// <param name="Repair">What the repairs get.</param>
/// <param name="Key">How the place is recognized later.</param>
/// <param name="Scope">The statement, or else the member or file.</param>
internal sealed record ErrorPlace(RepairPlace Repair, PlaceKey Key, AstNode Scope)
{
	/// <summary>
	/// Finds the place of an error in a script that was printed.
	/// </summary>
	/// <returns>The place, or null if the error is outside of the code.</returns>
	public static ErrorPlace? Find(OpenedScript script, CompilerMessage message, IRepairContext context)
	{
		return script.Find(message.Line, message.Column) is { } node ? Create(script, message, node, context) : null;
	}

	/// <summary>
	/// Describes the place of a node.
	/// </summary>
	public static ErrorPlace Create(OpenedScript script, CompilerMessage message, AstNode node, IRepairContext context)
	{
		EntityDeclaration? member = node.AncestorsAndSelf.OfType<EntityDeclaration>().FirstOrDefault();
		Statement? statement = node.AncestorsAndSelf.TakeWhile(ancestor => ancestor != member).OfType<Statement>().FirstOrDefault(ancestor => ancestor is not BlockStatement);
		PlaceKey key = new(script.RelativePath, PlaceMark.Of((AstNode?)member ?? script.Tree), statement is null ? null : PlaceMark.Of(statement));
		return new ErrorPlace(new RepairPlace(script, message, node, member, context), key, (AstNode?)statement ?? (AstNode?)member ?? script.Tree);
	}

	/// <summary>
	/// The member or file that the error is in.
	/// </summary>
	public AstNode MemberNode => (AstNode?)Repair.Member ?? Repair.Script.Tree;

	/// <summary>
	/// Whether the node is still in the script. Another repair can have taken it out.
	/// </summary>
	public bool Exists => Repair.Node.AncestorsAndSelf.Contains(Repair.Script.Tree);

	/// <summary>
	/// The members around the error, from the inside to the outside, without the types.
	/// </summary>
	public IEnumerable<EntityDeclaration> Members => Repair.Node.AncestorsAndSelf.OfType<EntityDeclaration>().TakeWhile(declaration => declaration is not (TypeDeclaration or DelegateDeclaration));

	/// <summary>
	/// The metadata tokens of the methods around the error.
	/// </summary>
	public IEnumerable<int> Methods => Members
		.Select(member => member.GetSymbol())
		.OfType<IEntity>()
		.SelectMany(member => MemberTokens.GetMethods(member, Repair.Script.Assembly));

	/// <summary>
	/// Whether the code around the error uses something from one of some assemblies.
	/// </summary>
	/// <param name="assemblies">The names of the assemblies.</param>
	public bool Uses(IReadOnlyCollection<string> assemblies)
	{
		if (assemblies.Count == 0)
		{
			return false;
		}
		if (assemblies.Any(assembly => Repair.Message.Text.Contains(assembly, StringComparison.Ordinal)))
		{
			return true;
		}
		// Of a type only its declaration counts, not everything in it.
		IEnumerable<AstNode> nodes = Scope is TypeDeclaration type ? type.BaseTypes.SelectMany(baseType => baseType.DescendantsAndSelf) : Scope is SyntaxTree ? Repair.Node.DescendantsAndSelf : Scope.DescendantsAndSelf;
		return nodes.Any(node => GetAssemblies(node).Any(assemblies.Contains));
	}

	private static IEnumerable<string> GetAssemblies(AstNode node)
	{
		IEnumerable<IModule?> modules =
		[
			(node.GetSymbol() as IEntity)?.ParentModule,
			node.GetResolveResult().Type.GetDefinition()?.ParentModule,
		];
		return modules.OfType<IModule>().Select(module => module.AssemblyName);
	}
}
