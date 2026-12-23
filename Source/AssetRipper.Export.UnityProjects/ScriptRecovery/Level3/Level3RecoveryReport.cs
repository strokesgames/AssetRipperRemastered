using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;

/// <summary>
/// How confident a recovered method body is.
/// </summary>
public enum RecoveryConfidence
{
	/// <summary>
	/// The body is known to be identical to the original: managed IL from a Mono game, or a compiler-generated pattern rebuilt from metadata.
	/// </summary>
	Exact,
	/// <summary>
	/// A body that is proven to do the same as the machine code. Where no proof is possible, on macOS, a simple method that matched a
	/// strict pattern whose meaning is unambiguous.
	/// </summary>
	High,
	/// <summary>
	/// A native method matched a pattern whose meaning depends on assumptions, for example about calling conventions. Not produced yet.
	/// </summary>
	Medium,
	/// <summary>
	/// A best-effort reconstruction that may be wrong. Never produced: such bodies are stubbed instead.
	/// </summary>
	Low,
	/// <summary>
	/// The body could not be recovered and is a safe stub.
	/// </summary>
	Stub,
}

/// <summary>
/// What Level 3 recovered, for the export report.
/// </summary>
/// <remarks>
/// Method bodies are filled in parallel, so recording is synchronized.
/// </remarks>
public sealed class Level3RecoveryReport
{
	private readonly Lock sync = new();

	public string Backend { get; set; } = "";
	public string InstructionSet { get; set; } = "";
	public bool NativeAnalysisAvailable { get; set; }

	/// <summary>
	/// Why native analysis is not available, if it is not.
	/// </summary>
	public string? NativeAnalysisNote { get; set; }

	public int Types { get; set; }
	public Dictionary<RecoveryConfidence, int> MethodsByConfidence { get; } = Enum.GetValues<RecoveryConfidence>().ToDictionary(c => c, _ => 0);

	/// <summary>
	/// The number of methods per recovery pattern, for example "constant return" or "auto-property accessor".
	/// </summary>
	public Dictionary<string, int> MethodsByPattern { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The number of stubbed methods per reason.
	/// </summary>
	public Dictionary<string, int> StubsByReason { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Methods recovered from native code, with the pattern that matched. Reports list the first ones after sorting.
	/// </summary>
	public List<(string Method, string Pattern, RecoveryConfidence Confidence)> RecoveredMethods { get; } = [];

	/// <summary>
	/// Methods whose native analysis was rejected, with the reason. Reports list the first ones after sorting.
	/// </summary>
	public List<(string Method, string Reason)> RejectedMethods { get; } = [];

	public int RejectedMethodCount { get; set; }

	/// <summary>
	/// Whether the engine that proves bodies against the machine code supports the binary. Without it, only simple patterns are
	/// recovered.
	/// </summary>
	public bool EngineAvailable { get; set; }

	/// <summary>
	/// Why the engine is not available, if it is not.
	/// </summary>
	public string? EngineNote { get; set; }

	/// <summary>
	/// The number of <c>extern</c> methods that have their <c>[DllImport]</c> back.
	/// </summary>
	public int LibraryImports { get; set; }

	/// <summary>
	/// The number of fields of auto-properties that are named after their property again.
	/// </summary>
	public int BackingFields { get; set; }

	/// <summary>
	/// The offsets in the structures of the IL2CPP runtime, and whether the code of the game proves them.
	/// </summary>
	public List<(string Offset, string Status)> RuntimeOffsets { get; } = [];

	/// <summary>
	/// The number of functions of the IL2CPP runtime for each role that was proven.
	/// </summary>
	public List<(string Role, int Count)> RuntimeHelpers { get; } = [];

	/// <summary>
	/// The number of direct calls in proven bodies for each way to identify the called method.
	/// </summary>
	public Dictionary<string, int> CalleesByEvidence { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The number of methods that were given up at each limit.
	/// </summary>
	public Dictionary<string, int> LimitsHit { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Bodies that were refused because they are not proven equivalent to the machine code, with the reason. The methods are stubs.
	/// </summary>
	public List<(string Method, string Reason)> RefusedBodies { get; } = [];

	/// <summary>
	/// The number of iterators for each way in which the source shows them.
	/// </summary>
	public Dictionary<string, int> Iterators { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Iterators whose source has the class that the compiler made of them, with the reason why it cannot have <c>yield return</c>.
	/// </summary>
	public List<(string Method, string Reason)> IteratorClasses { get; } = [];

	/// <summary>
	/// Game MonoBehaviours whose serialized data was read with the recovered types.
	/// </summary>
	public int SerializedLayoutsChecked { get; set; }

	/// <summary>
	/// Game MonoBehaviours whose serialized data the recovered types read exactly.
	/// </summary>
	public int SerializedLayoutsMatching { get; set; }

	/// <summary>
	/// Scripts with at least one MonoBehaviour that the recovered type does not read exactly.
	/// </summary>
	public List<string> SerializedLayoutMismatches { get; } = [];

	/// <summary>
	/// Script types with serialized data.
	/// </summary>
	public int SerializedTypes { get; set; }

	/// <summary>
	/// Serialized fields of those types, as Unity serializes them.
	/// </summary>
	public int SerializedFieldsExpected { get; set; }

	/// <summary>
	/// Serialized fields of types whose every MonoBehaviour read exactly.
	/// </summary>
	public int SerializedFieldsPreserved { get; set; }

	/// <summary>
	/// Serialized fields of types with a MonoBehaviour that did not read exactly.
	/// </summary>
	public int SerializedFieldsIncompatible { get; set; }

	/// <summary>
	/// Scripts whose type could not be resolved, with the reason.
	/// </summary>
	public List<string> UnresolvedSerializedTypes { get; } = [];

	public TimeSpan AnalysisTime { get; set; }

	public void Count(RecoveryConfidence confidence)
	{
		lock (sync)
		{
			MethodsByConfidence[confidence]++;
		}
	}

	public void Recovered(string method, string pattern, RecoveryConfidence confidence)
	{
		lock (sync)
		{
			MethodsByConfidence[confidence]++;
			MethodsByPattern[pattern] = MethodsByPattern.GetValueOrDefault(pattern) + 1;
			if (confidence != RecoveryConfidence.Exact)
			{
				RecoveredMethods.Add((method, pattern, confidence));
			}
		}
	}

	public void Stubbed(string method, string reason, bool analyzed)
	{
		lock (sync)
		{
			MethodsByConfidence[RecoveryConfidence.Stub]++;
			StubsByReason[reason] = StubsByReason.GetValueOrDefault(reason) + 1;
			if (analyzed)
			{
				RejectedMethodCount++;
				RejectedMethods.Add((method, reason));
			}
		}
	}

	/// <summary>
	/// Counts the direct calls of a proven body.
	/// </summary>
	public void CalleesFound(IEnumerable<string> evidence)
	{
		lock (sync)
		{
			foreach (string kind in evidence)
			{
				CalleesByEvidence[kind] = CalleesByEvidence.GetValueOrDefault(kind) + 1;
			}
		}
	}

	/// <summary>
	/// Notes a method that needed more work than allowed.
	/// </summary>
	public void LimitHit(string limit)
	{
		lock (sync)
		{
			LimitsHit[limit] = LimitsHit.GetValueOrDefault(limit) + 1;
		}
	}

	/// <summary>
	/// Notes a body that the engine refused.
	/// </summary>
	public void Refused(string method, string reason)
	{
		lock (sync)
		{
			RefusedBodies.Add((method, reason));
		}
	}

	/// <summary>
	/// Notes how the source shows an iterator.
	/// </summary>
	/// <param name="method">The iterator.</param>
	/// <param name="outcome">How it looks.</param>
	/// <param name="problem">Why it is shown as a class, or null.</param>
	internal void IteratorFinished(string method, IteratorOutcome outcome, string? problem)
	{
		string text = outcome switch
		{
			IteratorOutcome.Source => "yield return",
			IteratorOutcome.Class => "class of the compiler",
			_ => "no code",
		};
		lock (sync)
		{
			Iterators[text] = Iterators.GetValueOrDefault(text) + 1;
			if (problem is not null)
			{
				IteratorClasses.Add((method, problem));
			}
		}
	}

	private static int Compare(string a, string b, string tieA, string tieB)
	{
		int comparison = string.CompareOrdinal(a, b);
		return comparison != 0 ? comparison : string.CompareOrdinal(tieA, tieB);
	}

	/// <summary>
	/// Sorts the lists, so the report does not depend on the order methods were processed in.
	/// </summary>
	public void Sort()
	{
		lock (sync)
		{
			RecoveredMethods.Sort((a, b) => Compare(a.Method, b.Method, a.Pattern, b.Pattern));
			RejectedMethods.Sort((a, b) => Compare(a.Method, b.Method, a.Reason, b.Reason));
			RefusedBodies.Sort((a, b) => Compare(a.Method, b.Method, a.Reason, b.Reason));
			IteratorClasses.Sort((a, b) => Compare(a.Method, b.Method, a.Reason, b.Reason));
			SerializedLayoutMismatches.Sort(StringComparer.Ordinal);
			UnresolvedSerializedTypes.Sort(StringComparer.Ordinal);
		}
	}
}
