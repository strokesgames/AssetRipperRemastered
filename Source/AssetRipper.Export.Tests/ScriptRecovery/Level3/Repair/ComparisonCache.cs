using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Security.Cryptography;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Remembers what a comparison said about two bodies, so that another run only has to compare the methods that have changed.
/// </summary>
/// <remarks>
/// Every result is written at once, so a run that is stopped can go on later. A result that needed the code of other methods is not
/// remembered, because that code may change, and neither is a difference, which always has to be found again. The file has to be deleted when the comparison itself changes.
/// </remarks>
internal sealed class ComparisonCache : IDisposable
{
	private readonly Dictionary<string, (BodyComparison Result, string? Detail)> known = new(StringComparer.Ordinal);
	private readonly StreamWriter writer;
	private readonly Lock sync = new();

	/// <param name="path">The file. It is created if it does not exist.</param>
	public ComparisonCache(string path)
	{
		if (File.Exists(path))
		{
			foreach (string line in File.ReadLines(path))
			{
				// The last line can end in the middle.
				string[] parts = line.Split('\t', 3);
				if (parts.Length == 3 && Enum.TryParse(parts[1], out BodyComparison result) && result is not BodyComparison.Different)
				{
					known[parts[0]] = (result, parts[2].Length == 0 ? null : parts[2]);
				}
			}
		}
		writer = File.AppendText(path);
		writer.WriteLine();
		writer.AutoFlush = true;
	}

	/// <summary>
	/// The result for two bodies, or null if they were never compared.
	/// </summary>
	public (BodyComparison Result, string? Detail)? Find(string key)
	{
		return known.TryGetValue(key, out (BodyComparison, string?) result) ? result : null;
	}

	/// <summary>
	/// Remembers a result.
	/// </summary>
	public void Add(string key, BodyComparison result, string? detail)
	{
		if (detail?.Contains("expanded: ", StringComparison.Ordinal) is true)
		{
			return;
		}
		lock (sync)
		{
			writer.WriteLine($"{key}\t{result}\t{detail?.ReplaceLineEndings(" ").Replace('\t', ' ')}");
		}
	}

	/// <summary>
	/// A text that is another one if anything in one of two bodies is another one.
	/// </summary>
	public static string GetKey(MethodDefinition method, CilMethodBody recovered, CilMethodBody compiled)
	{
		StringBuilder text = new(method.FullName);
		Append(recovered);
		Append(compiled);
		return Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(text.ToString())), 0, 16);

		void Append(CilMethodBody body)
		{
			body.Instructions.CalculateOffsets();
			text.AppendLine().AppendJoin(' ', body.LocalVariables.Select(l => l.VariableType.FullName)).AppendLine();
			foreach (AsmResolver.PE.DotNet.Cil.CilInstruction instruction in body.Instructions)
			{
				text.AppendLine(instruction.ToString());
			}
			foreach (CilExceptionHandler handler in body.ExceptionHandlers)
			{
				text.AppendLine($"{handler.HandlerType} {handler.TryStart?.Offset} {handler.TryEnd?.Offset} {handler.HandlerStart?.Offset} {handler.HandlerEnd?.Offset} {handler.FilterStart?.Offset} {handler.ExceptionType?.FullName}");
			}
		}
	}

	public void Dispose()
	{
		writer.Dispose();
	}
}
