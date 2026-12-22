namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// What the machine code says about a body that the engine did not generate.
/// </summary>
internal enum BodyVerdict
{
	/// <summary>The body is proven equivalent to the machine code.</summary>
	Proven,
	/// <summary>The body does something else than the machine code, or a handler is missing in it.</summary>
	Refused,
	/// <summary>The engine does not understand the machine code or the body well enough to tell.</summary>
	Undecided,
}
