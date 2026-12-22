using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Primitives;
using System.Globalization;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Corpus;

/// <summary>
/// What a test is told about the runtime of a game, instead of finding it out.
/// </summary>
internal sealed class CorpusRuntime : IRuntimeLayout, IRuntimeHelpers
{
	private readonly Dictionary<ulong, RuntimeHelper> helpers = [];
	private readonly Dictionary<RuntimeOffset, int> offsets = [];

	/// <summary>
	/// Reads the helpers from a file with one line for each: the address in hexadecimal, the name of the role, and 1 if the function
	/// never returns.
	/// </summary>
	public CorpusRuntime(string helperFile, string version)
	{
		foreach (string line in File.ReadLines(helperFile).Where(l => l.Length > 0))
		{
			string[] parts = line.Split(' ');
			ulong address = ulong.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
			helpers.Add(address, new RuntimeHelper(address, Enum.Parse<HelperRole>(parts[1]), parts[2] == "1"));
		}
		offsets.Add(RuntimeOffset.ObjectClass, 0);
		offsets.Add(RuntimeOffset.ClassStaticFields, 184);
		offsets.Add(RuntimeOffset.ClassConstructorFinished, UnityVersion.Parse(version).GreaterThanOrEquals(6000) ? 228 : 224);
		offsets.Add(RuntimeOffset.ClassVirtualTable, 312);
	}

	public RuntimeOffsetStatus GetStatus(RuntimeOffset offset)
	{
		return offsets.ContainsKey(offset) ? RuntimeOffsetStatus.Proven : RuntimeOffsetStatus.Unproven;
	}

	public bool TryGet(RuntimeOffset offset, out int value)
	{
		return offsets.TryGetValue(offset, out value);
	}

	public RuntimeHelper? Find(ulong address)
	{
		return helpers.GetValueOrDefault(address);
	}

	public IReadOnlyList<RuntimeHelper> GetAll(HelperRole role)
	{
		return [.. helpers.Values.Where(h => h.Role == role)];
	}
}
