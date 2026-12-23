namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// How shared code gets from its own <c>MethodInfo</c> to a table of pointers.
/// </summary>
/// <param name="ClassOffset">The offset in the <c>MethodInfo</c> at which it reads the first pointer, which should be that of its class.</param>
/// <param name="ContextOffset">The offset from there at which it reads the address of the table.</param>
internal readonly record struct ClassContextAccess(int ClassOffset, int ContextOffset);
