namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Marks a declaration in the syntax tree that <see cref="MissingMemberRepair"/> has added.
/// </summary>
/// <param name="Member">The member of the base type or interface that it is for, as the compiler writes it.</param>
internal sealed record AddedMember(string Member);
