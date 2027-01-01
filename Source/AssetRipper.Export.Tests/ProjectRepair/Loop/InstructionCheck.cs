using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using ICSharpCode.Decompiler.Disassembler;
using ICSharpCode.Decompiler.Metadata;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Compares the instructions of two methods without what they refer to. That is enough for code that the same compiler made from a small game.
/// </summary>
internal sealed class InstructionCheck(string gameFolder) : ILogicCheck
{
	public IReadOnlyList<MethodLogic> Check(IReadOnlyList<LogicQuestion> assemblies, ExportControl? control)
	{
		List<MethodLogic> results = [];
		foreach (LogicQuestion question in assemblies)
		{
			using PEFile before = new(Path.Combine(gameFolder, $"{question.Assembly}.dll"), PEStreamOptions.PrefetchEntireImage);
			using PEFile after = new(question.Library, PEStreamOptions.PrefetchEntireImage);
			ILookup<string, string> compiled = after.Metadata.MethodDefinitions.ToLookup(method => GetName(after, method), method => GetInstructions(after, method), StringComparer.Ordinal);
			foreach (MethodDefinitionHandle method in before.Metadata.MethodDefinitions.Where(method => !question.Replaced.Contains(MetadataTokens.GetToken(method))))
			{
				string name = GetName(before, method);
				LogicResult result = !compiled.Contains(name) ? LogicResult.Missing : compiled[name].Contains(GetInstructions(before, method)) ? LogicResult.Same : LogicResult.Different;
				results.Add(new MethodLogic(new MethodKey(question.Assembly, MetadataTokens.GetToken(method)), name, result, null));
			}
		}
		return results;
	}

	private static string GetName(PEFile file, MethodDefinitionHandle handle)
	{
		MethodDefinition method = file.Metadata.GetMethodDefinition(handle);
		return $"{file.Metadata.GetString(file.Metadata.GetTypeDefinition(method.GetDeclaringType()).Name)}.{file.Metadata.GetString(method.Name)}";
	}

	private static string GetInstructions(PEFile file, MethodDefinitionHandle handle)
	{
		int address = file.Metadata.GetMethodDefinition(handle).RelativeVirtualAddress;
		if (address == 0)
		{
			return "";
		}
		List<ILOpCode> codes = [];
		BlobReader reader = file.GetMethodBody(address).GetILReader();
		while (reader.RemainingBytes > 0)
		{
			ILOpCode code = reader.DecodeOpCode();
			reader.SkipOperand(code);
			codes.Add(code);
		}
		return string.Join(' ', codes);
	}
}
