using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// A comparison that calls a method different when the scripts have a certain text. All others are the same.
/// </summary>
internal sealed class FakeCheck : ILogicCheck
{
	private readonly List<Rule> rules = [];
	private readonly List<Rule> newMethods = [];

	/// <summary>
	/// The questions that were asked.
	/// </summary>
	public List<LogicQuestion> Questions { get; } = [];

	/// <summary>
	/// Thrown by every comparison, or null.
	/// </summary>
	public Exception? Failure { get; set; }

	/// <summary>
	/// Gives a method another result than "the same".
	/// </summary>
	/// <param name="method">The name of the method.</param>
	/// <param name="text">The text that the scripts need for that, or an empty one for always.</param>
	/// <param name="result">The result.</param>
	public FakeCheck With(string method, string text, LogicResult result = LogicResult.Different)
	{
		rules.Add(new Rule(method, text, result));
		return this;
	}

	/// <summary>
	/// Says that a method which the game does not have gets the calls of another one.
	/// </summary>
	/// <param name="fullName">The full name of the new method.</param>
	/// <param name="text">The text that the scripts need for that.</param>
	public FakeCheck WithNew(string fullName, string text)
	{
		newMethods.Add(new Rule(fullName, text, LogicResult.Different));
		return this;
	}

	public IReadOnlyList<MethodLogic> Check(IReadOnlyList<LogicQuestion> assemblies, ExportControl? control)
	{
		control?.Checkpoint();
		Questions.AddRange(assemblies);
		if (Failure is not null)
		{
			throw Failure;
		}
		List<MethodLogic> results = [];
		foreach (LogicQuestion question in assemblies)
		{
			string scripts = File.ReadAllText(question.Library);
			string game = Path.Combine(Path.GetDirectoryName(question.Library)!, "..", "..", "Game", $"{question.Assembly}.dll");
			using PEReader file = new(File.OpenRead(game));
			MetadataReader metadata = file.GetMetadataReader();
			foreach (MethodDefinitionHandle handle in metadata.MethodDefinitions)
			{
				int token = MetadataTokens.GetToken(handle);
				string name = metadata.GetString(metadata.GetMethodDefinition(handle).Name);
				LogicResult result = question.Stubs.Contains(token)
					? LogicResult.EmptyBefore
					: rules.FirstOrDefault(rule => rule.Method == name && scripts.Contains(rule.Text, StringComparison.Ordinal))?.Result ?? LogicResult.Same;
				results.Add(new MethodLogic(new MethodKey(question.Assembly, token), name, result, null));
			}
			results.AddRange(newMethods.Where(rule => scripts.Contains(rule.Text, StringComparison.Ordinal)).Select(rule => new MethodLogic(new MethodKey(question.Assembly, 0), rule.Method, rule.Result, null)));
		}
		return results;
	}

	private sealed record Rule(string Method, string Text, LogicResult Result);
}
