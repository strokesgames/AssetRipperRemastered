using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// The place of an error in a script.
/// </summary>
/// <param name="Script">The script.</param>
/// <param name="Message">The error.</param>
/// <param name="Node">The innermost node at the position of the error.</param>
/// <param name="Member">The member or type around it, or null if there is none.</param>
/// <param name="Context">What is known about the rest of the game and the project.</param>
internal sealed record RepairPlace(OpenedScript Script, CompilerMessage Message, AstNode Node, EntityDeclaration? Member, IRepairContext Context);
