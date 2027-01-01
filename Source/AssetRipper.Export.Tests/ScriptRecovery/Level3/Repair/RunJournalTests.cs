using AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// What a second start knows about the runs of the first one.
/// </summary>
internal class RunJournalTests
{
	[Test]
	public async Task OnlyAMethodThatEndedTheProcessIsLeftOut()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(RunJournalTests)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		string path = Path.Combine(folder, "runs.tsv");
		try
		{
			using (RunJournal first = new(path))
			{
				first.Start("a", "A");
				first.Finish("a", ExecutionVerdict.TheSame, "fine");
				first.Start("b", "B");
				first.Finish("b", ExecutionVerdict.Different, "one\tinstead of\ntwo");
				first.Start("c", "C");
			}

			using RunJournal second = new(path);
			using (Assert.Multiple())
			{
				await Assert.That(second.Find("a")).IsEqualTo((ExecutionVerdict.TheSame, "fine"));
				await Assert.That(second.Find("b")).IsNull().Because("a difference has to be found again");
				await Assert.That(second.Find("c")!.Value.Verdict).IsEqualTo(ExecutionVerdict.NeverFinished);
				await Assert.That(second.Find("d")).IsNull();
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}
}
