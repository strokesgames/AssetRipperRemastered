using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using System.Security.Cryptography;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// A short text that is another one if anything in a body is another one.
/// </summary>
internal static class BodyPrint
{
	public static string Create(CilMethodBody body)
	{
		body.Instructions.CalculateOffsets();
		StringBuilder text = new();
		text.AppendJoin(' ', body.LocalVariables.Select(l => l.VariableType.FullName)).AppendLine();
		foreach (CilInstruction instruction in body.Instructions)
		{
			text.Append(instruction).AppendLine();
		}
		foreach (CilExceptionHandler handler in body.ExceptionHandlers)
		{
			text.AppendLine($"{handler.HandlerType} {handler.TryStart?.Offset} {handler.TryEnd?.Offset} {handler.HandlerStart?.Offset} {handler.HandlerEnd?.Offset} {handler.FilterStart?.Offset} {handler.ExceptionType?.FullName}");
		}
		return Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(text.ToString())), 0, 16);
	}
}
