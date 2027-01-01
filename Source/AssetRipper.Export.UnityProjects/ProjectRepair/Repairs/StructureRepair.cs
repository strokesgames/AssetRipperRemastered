using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Lets a constructor of a structure clear all fields first, with <c>: this()</c>.
/// </summary>
/// <remarks>
/// C# wants a value for each field before the constructor does anything else with the structure. The property of a game that was compiled
/// as <c>{ get; set; }</c> counts as such a value, but not the property with a body that the export makes of it.
/// </remarks>
internal sealed class StructureRepair : IScriptRepair
{
	public string Name => "Structure";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code)
	{
		return code is "CS0171" or "CS0188" or "CS0843";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (path.Count == 0 || RepairNodes.GetDeclaration(path[0]) is not ConstructorDeclaration { Initializer: null, Parameters.Count: > 0 } constructor)
		{
			return null;
		}
		if (constructor.HasModifier(Modifiers.Static) || RepairNodes.GetType(constructor)?.Definition.Kind is not TypeKind.Struct)
		{
			return null;
		}
		constructor.Initializer = new ConstructorInitializer(ConstructorInitializerType.This);
		return new RepairChange(RepairEffect.ClearsStructure, "The constructor clears all fields first, because C# wants a value for each of them.", RepairNodes.GetEntities(constructor));
	}
}
