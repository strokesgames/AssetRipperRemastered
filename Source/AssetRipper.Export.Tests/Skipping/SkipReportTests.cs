using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;

namespace AssetRipper.Export.Tests.Skipping;

internal class SkipReportTests
{
	private static SkipStep Step { get; } = new("could not be used", "It is missing.");

	/// <summary>
	/// The metadata of a damaged script is read when its name is asked for, so also naming it can throw.
	/// </summary>
	[Test]
	public async Task ThingThatCannotBeNamedIsStillReported()
	{
		SkipReport report = new(LogCategory.Import);

		bool finished = report.Run(new Nameless(), Step, _ => throw new InvalidOperationException("Simulated failure."));

		using (Assert.Multiple())
		{
			await Assert.That(finished).IsFalse();
			await Assert.That(report.GetItems().Single().ToString()).IsEqualTo("A damaged Nameless could not be used: Simulated failure. It is missing.");
		}
	}

	[Test]
	public async Task ThingThatFailsSeveralTimesForTheSameReasonIsAddedOnce()
	{
		SkipReport report = new(LogCategory.Import);

		report.AddOnce("Texture", Step, new InvalidOperationException("The size is wrong."));
		report.AddOnce("Texture", Step, new InvalidOperationException("The size is wrong."));
		report.AddOnce("Other texture", Step, new InvalidOperationException("The size is wrong."));

		await Assert.That(string.Join(' ', report.GetItems().Select(item => item.Name))).IsEqualTo("Texture Other texture");
	}

	[Test]
	public async Task ReasonWithSeveralLinesIsOneLine()
	{
		SkippedItem item = new("Texture", "level0", Step, new ArgumentOutOfRangeException("length", -1, "It must not be negative.").Message);

		await Assert.That(item.ToString()).IsEqualTo("Texture in 'level0' could not be used: It must not be negative. (Parameter 'length') Actual value was -1. It is missing.");
	}

	private sealed class Nameless
	{
		public override string ToString() => throw new InvalidDataException("Simulated damage.");
	}
}
