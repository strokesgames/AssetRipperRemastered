using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

/// <summary>
/// Tests for the memory of answers that forgets the oldest ones.
/// </summary>
internal class RecentAnswersTests
{
	private int count;

	[Test]
	public async Task AnAnswerIsKnownUntilTwoHalvesWereFilled()
	{
		RecentAnswers<int, string> answers = new(2);
		Ask(answers, 1, 2, 3);
		Ask(answers, 1);
		int stillKnown = count;
		Ask(answers, 4, 5, 6, 7, 8, 9);
		Ask(answers, 1);

		using (Assert.Multiple())
		{
			await Assert.That(stillKnown).IsEqualTo(3);
			await Assert.That(count).IsEqualTo(10);
			await Assert.That(answers.TryGet(9, out string? last)).IsTrue();
			await Assert.That(last).IsEqualTo("9");
			await Assert.That(answers.TryGet(2, out _)).IsFalse();
		}
	}

	[Test]
	public async Task WhatIsAskedForAgainAndAgainIsNeverForgotten()
	{
		RecentAnswers<int, string> answers = new(4);
		Ask(answers, 0);
		for (int i = 1; i < 100; i++)
		{
			Ask(answers, i, 0);
		}

		await Assert.That(count).IsEqualTo(100);
	}

	[Test]
	public async Task TheFirstAnswerCounts()
	{
		RecentAnswers<int, string> answers = new(10);
		string first = answers.Add(1, "first");
		string second = answers.Add(1, "second");

		await Assert.That(first).IsEqualTo("first");
		await Assert.That(second).IsEqualTo("first");
	}

	private void Ask(RecentAnswers<int, string> answers, params ReadOnlySpan<int> questions)
	{
		foreach (int question in questions)
		{
			if (!answers.TryGet(question, out _))
			{
				count++;
				answers.Add(question, question.ToString());
			}
		}
	}
}
