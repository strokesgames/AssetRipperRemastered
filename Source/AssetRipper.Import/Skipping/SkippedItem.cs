using System.Text;

namespace AssetRipper.Import.Skipping;

/// <summary>
/// One thing that was left out or changed because it could not be handled as it is.
/// </summary>
/// <param name="Name">What was left out, such as "AnimationClip 'Run' (path ID 12)".</param>
/// <param name="File">The game file it comes from, or null when it is not from one file.</param>
/// <param name="Step">The step that was left out for it.</param>
/// <param name="Reason">Why the step failed, or null when <see cref="SkipStep.Problem"/> says it already.</param>
public sealed record SkippedItem(string Name, string? File, SkipStep Step, string? Reason)
{
	/// <summary>
	/// States what was left out and why, such as
	/// "AnimationClip 'Run' (path ID 12) in 'sharedassets0.assets' could not be read: The data is too short. It is not exported.".
	/// </summary>
	public override string ToString()
	{
		StringBuilder builder = new();
		builder.Append(Name);
		if (!string.IsNullOrEmpty(File))
		{
			builder.Append(" in '").Append(File).Append('\'');
		}
		builder.Append(' ').Append(Step.Problem);
		if (string.IsNullOrEmpty(Reason))
		{
			builder.Append('.');
		}
		else
		{
			// The messages of some exceptions have several lines.
			string reason = Reason.ReplaceLineEndings(" ").TrimEnd();
			builder.Append(": ").Append(reason);
			if (!reason.EndsWith('.'))
			{
				builder.Append('.');
			}
		}
		return builder.Append(' ').Append(Step.Result).ToString();
	}
}
