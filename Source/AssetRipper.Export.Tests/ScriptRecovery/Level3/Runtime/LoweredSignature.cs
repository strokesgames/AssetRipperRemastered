using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Globalization;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The parameters of a function after a C++ compiler has split structures into what it passes.
/// </summary>
/// <remarks>
/// What is left for the platform is simple: the next general or vector register, or the next place on the stack.
/// </remarks>
internal sealed class LoweredSignature
{
	private readonly bool isWindows;
	private readonly string result;
	private readonly string[] parameters;
	private readonly Register[] generalRegisters;
	private int position;
	private int general;
	private int vector;
	private int stack;

	/// <param name="platform">The platform.</param>
	/// <param name="result">The result, with <c>+</c> between two parts.</param>
	/// <param name="parameters">The parameters.</param>
	public LoweredSignature(NativePlatform platform, string result, string[] parameters)
	{
		isWindows = platform is NativePlatform.Windows;
		this.result = result;
		this.parameters = parameters;
		generalRegisters = isWindows
			? [Register.RCX, Register.RDX, Register.R8, Register.R9]
			: [Register.RDI, Register.RSI, Register.RDX, Register.RCX, Register.R8, Register.R9];
		stack = isWindows ? 40 : 8;
	}

	/// <summary>
	/// Says where a placement differs, or returns null if it does not.
	/// </summary>
	public string? FindDifference(MethodPlacement placement)
	{
		bool returnsThroughMemory = parameters is ["sret", ..];
		if (returnsThroughMemory)
		{
			if (placement.ReturnBuffer != Next("p"))
			{
				return $"the result goes to {placement.ReturnBuffer}";
			}
		}
		else if (placement.ReturnBuffer is not null || !FitsResult(placement))
		{
			return $"the result is {result} and not {string.Join("+", placement.ReturnPieces)}";
		}
		foreach (ArgumentPlacement argument in placement.Arguments)
		{
			bool isOnStack = position < parameters.Length && parameters[position] == "mem";
			foreach (PlacedPiece piece in argument.Pieces)
			{
				string parameter = position < parameters.Length ? parameters[position] : "";
				bool fits = isOnStack
					? piece.Location == NextStack()
					: piece.Location == Next(parameter) && Fits(piece, parameter) && (!argument.IsIndirect || parameter == "p");
				if (!fits)
				{
					return $"{argument.Type} is passed as {parameter} and not as {piece}";
				}
			}
			position += isOnStack ? 1 : 0;
		}
		return position != parameters.Length - 1 || parameters[position] != "p" || placement.MethodInfo != Next("p")
			? $"the method is at {placement.MethodInfo}"
			: null;
	}

	private bool FitsResult(MethodPlacement placement)
	{
		string[] parts = result == "void" ? [] : result.Split('+');
		int generalCount = 0;
		int vectorCount = 0;
		return parts.Length == placement.ReturnPieces.Length && parts.Zip(placement.ReturnPieces).All(pair =>
		{
			Register register = IsVector(pair.First) ? Register.XMM0 + vectorCount++ : generalCount++ == 0 ? Register.RAX : Register.RDX;
			return pair.Second.Location == NativeLocation.InRegister(register) && Fits(pair.Second, pair.First);
		});
	}

	private NativeLocation Next(string parameter)
	{
		int index = position++;
		if (isWindows)
		{
			return index >= generalRegisters.Length
				? NativeLocation.OnStack(8 + index * 8)
				: NativeLocation.InRegister(IsVector(parameter) ? Register.XMM0 + index : generalRegisters[index]);
		}
		return IsVector(parameter)
			? vector < 8 ? NativeLocation.InRegister(Register.XMM0 + vector++) : NextStack()
			: general < generalRegisters.Length ? NativeLocation.InRegister(generalRegisters[general++]) : NextStack();
	}

	private NativeLocation NextStack()
	{
		stack += 8;
		return NativeLocation.OnStack(stack - 8);
	}

	private static bool IsVector(string parameter)
	{
		return parameter is "f32" or "f64" or "v64";
	}

	/// <summary>
	/// Whether a piece fits what is passed. The compiler can pass more bytes than there are.
	/// </summary>
	private static bool Fits(PlacedPiece piece, string parameter)
	{
		return parameter switch
		{
			"f32" => piece.Size == 4,
			"f64" or "v64" or "p" => piece.Size == 8,
			_ => int.TryParse(parameter.AsSpan(1), CultureInfo.InvariantCulture, out int bits) && bits is <= 64 && bits >= piece.Size * 8,
		};
	}
}
