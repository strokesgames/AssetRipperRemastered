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
	/// A simple native method matched a strict pattern whose meaning is unambiguous.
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
			SerializedLayoutMismatches.Sort(StringComparer.Ordinal);
			UnresolvedSerializedTypes.Sort(StringComparer.Ordinal);
		}
	}
}
