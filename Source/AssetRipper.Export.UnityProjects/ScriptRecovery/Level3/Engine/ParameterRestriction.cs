namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Which types can replace a generic parameter.
/// </summary>
internal enum ParameterRestriction
{
	/// <summary>Any type.</summary>
	None,
	/// <summary>Only reference types.</summary>
	Reference,
	/// <summary>Only structures and enums.</summary>
	Structure,
}
