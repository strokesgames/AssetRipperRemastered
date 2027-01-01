using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// Remembers the answers that took some work, because most methods stay as they are until the next question.
/// </summary>
/// <remarks>
/// An answer that needed the code of other methods only counts as long as their assemblies are the same files.
/// </remarks>
internal sealed class KnownAnswers
{
	private readonly ConcurrentDictionary<MethodKey, Answer> answers = new();
	private IReadOnlyDictionary<string, string> libraries = new Dictionary<string, string>();

	/// <summary>
	/// Sets the files of the next questions.
	/// </summary>
	public void SetLibraries(IEnumerable<LogicQuestion> questions)
	{
		libraries = questions.ToDictionary(q => q.Assembly, q => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(q.Library))), StringComparer.Ordinal);
	}

	/// <summary>
	/// The earlier answer for a method, or null if there is none or if it may be another one now.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="body">Its compiled body.</param>
	public (LogicResult Result, string? Detail)? Find(CheckedMethod method, CilMethodBody body)
	{
		return answers.TryGetValue(method.Key, out Answer? answer) && answer.Print == BodyPrint.Create(body) && (answer.IsThorough || !method.IsTouched) && answer.Used.All(u => libraries.GetValueOrDefault(u.Key, "") == u.Value)
			? (answer.Result, answer.Detail)
			: null;
	}

	/// <summary>
	/// Remembers an answer.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="body">Its compiled body.</param>
	/// <param name="result">The answer.</param>
	/// <param name="detail">What it says about the method.</param>
	/// <param name="used">The other methods whose code it needed.</param>
	public void Add(CheckedMethod method, CilMethodBody body, LogicResult result, string? detail, IEnumerable<MethodDefinition> used)
	{
		KeyValuePair<string, string>[] files = [.. used.Select(u => u.DeclaringModule?.Assembly?.Name?.Value ?? "").Distinct().Select(n => KeyValuePair.Create(n, libraries.GetValueOrDefault(n, "")))];
		answers[method.Key] = new Answer(BodyPrint.Create(body), method.IsTouched, result, detail, files);
	}

	private sealed record Answer(string Print, bool IsThorough, LogicResult Result, string? Detail, KeyValuePair<string, string>[] Used);
}
