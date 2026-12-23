namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// What happens in a method if an effect throws an exception, as seen by whoever evaluates the method.
/// </summary>
internal abstract class ExceptionWay
{
	/// <summary>
	/// Whether an exception makes no difference between two effects, so that they may change places.
	/// </summary>
	/// <param name="a">What happens if one of them throws, or null if the exception leaves the method.</param>
	/// <param name="b">The same for the other one.</param>
	public static bool AreSame(ExceptionWay? a, ExceptionWay? b)
	{
		return ReferenceEquals(a, b) || (a is not null && b is not null && a.IsSameAs(b));
	}

	/// <summary>
	/// Whether another way leads to the same place with the same values.
	/// </summary>
	protected abstract bool IsSameAs(ExceptionWay other);
}
