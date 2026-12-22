namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// How a <see cref="KeyedTrack{T}"/> gets from one key to the next.
/// </summary>
internal enum TrackInterpolation
{
	/// <summary>
	/// The value moves in a straight line, or along the shortest arc for a rotation.
	/// </summary>
	Linear,
	/// <summary>
	/// The value stays the same until the next key.
	/// </summary>
	Step,
}
