using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Declares something as <see cref="object"/> whose type the compiler made for <c>new { ... }</c> and that no source can name.
/// </summary>
/// <remarks>
/// Such a type only gets into a declaration if the code around it could not be recovered: then the class that the compiler made for a
/// lambda is a normal class in the source.
/// </remarks>
internal sealed class AnonymousTypeRepair : IScriptRepair
{
	public string Name => "AnonymousType";

	public RepairLevel Level => RepairLevel.Declaration;

	public bool Handles(string code)
	{
		return code is "CS0234" or "CS0246";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		if (place.GetPath().OfType<AstType>().LastOrDefault() is not { Parent: { } parent } written)
		{
			return null;
		}
		IType type = written.GetResolveResult().Type;
		if (parent is not (FieldDeclaration or PropertyDeclaration or MethodDeclaration or ParameterDeclaration { ParameterModifier: ReferenceKind.None })
			|| parent is MethodDeclaration method && method.ReturnType != written
			|| !TypeNames.IsObject(type)
			|| !TypeNames.HasAnonymousType(type))
		{
			return null;
		}
		IReadOnlyList<IEntity> entities = RepairNodes.GetEntities(written);
		written.ReplaceWith(new PrimitiveType("object"));
		return new RepairChange(RepairEffect.SameCode, "The type is object here, because the compiler made the real one and source code has no name for it.", entities);
	}
}
