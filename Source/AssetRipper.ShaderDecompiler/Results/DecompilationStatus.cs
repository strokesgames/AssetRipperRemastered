namespace AssetRipper.ShaderDecompiler.Results;

/// <summary>
/// How completely a shader, pass, variant or stage was decompiled.
/// </summary>
public enum DecompilationStatus
{
	/// <summary>
	/// Everything was converted.
	/// </summary>
	Ok,
	/// <summary>
	/// Output was produced, but some parts are missing or approximated.
	/// </summary>
	Partial,
	/// <summary>
	/// Nothing usable was produced.
	/// </summary>
	Failed,
	/// <summary>
	/// There was nothing to decompile, such as a UsePass or a pass without programs.
	/// </summary>
	Skipped,
}

/// <summary>
/// Combines statuses.
/// </summary>
public static class DecompilationStatusExtensions
{
	/// <summary>
	/// Combines the statuses of the parts of something: all ok is ok, all failed is failed, anything else is partial.
	/// Skipped parts are ignored.
	/// </summary>
	public static DecompilationStatus Combine(IEnumerable<DecompilationStatus> statuses)
	{
		bool any = false;
		bool anyOk = false;
		bool anyFailed = false;
		bool anyPartial = false;
		foreach (DecompilationStatus status in statuses)
		{
			switch (status)
			{
				case DecompilationStatus.Ok:
					anyOk = true;
					any = true;
					break;
				case DecompilationStatus.Partial:
					anyPartial = true;
					any = true;
					break;
				case DecompilationStatus.Failed:
					anyFailed = true;
					any = true;
					break;
			}
		}
		if (!any)
		{
			return DecompilationStatus.Skipped;
		}
		if (anyPartial || (anyOk && anyFailed))
		{
			return DecompilationStatus.Partial;
		}
		return anyFailed ? DecompilationStatus.Failed : DecompilationStatus.Ok;
	}
}
