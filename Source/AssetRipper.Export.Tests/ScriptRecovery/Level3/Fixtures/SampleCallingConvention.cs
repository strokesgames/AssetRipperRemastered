using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// Both calling conventions for methods without structures.
/// </summary>
internal sealed class SampleCallingConvention : ICallingConvention
{
	private static readonly Register[] WindowsIntegers = [Register.RCX, Register.RDX, Register.R8, Register.R9];
	private static readonly Register[] SystemVIntegers = [Register.RDI, Register.RSI, Register.RDX, Register.RCX, Register.R8, Register.R9];
	private static readonly NativeRegister[] CommonPreserved = [Register.RBX, Register.RBP, Register.RSP, Register.R12, Register.R13, Register.R14, Register.R15];
	private readonly bool isWindows;

	public RegisterFile Registers => RegisterFile.X64;

	public int ShadowSpace => isWindows ? 32 : 0;

	public SampleCallingConvention(NativePlatform platform)
	{
		isWindows = platform is NativePlatform.Windows;
	}

	public MethodPlacement GetPlacement(ManagedMethod method)
	{
		int integers = 0;
		int floats = 0;
		int stack = 8 + ShadowSpace;
		ImmutableArray<ArgumentPlacement>.Builder arguments = ImmutableArray.CreateBuilder<ArgumentPlacement>();
		foreach (ManagedType type in method.ArgumentTypes)
		{
			NativeLocation location = Next(type.Kind is ManagedTypeKind.Float);
			arguments.Add(new ArgumentPlacement(type, [new PlacedPiece(location, 0, GetSize(type))], false));
		}
		ManagedType returnType = method.ReturnType;
		Register returnRegister = returnType.Kind is ManagedTypeKind.Float ? Register.XMM0 : Register.RAX;
		ImmutableArray<PlacedPiece> returnPieces = returnType.Kind is ManagedTypeKind.Void
			? []
			: [new PlacedPiece(NativeLocation.InRegister(returnRegister), 0, GetSize(returnType))];
		return new MethodPlacement(arguments.ToImmutable(), Next(false), returnPieces, null, !isWindows);

		NativeLocation Next(bool isFloat)
		{
			// Windows counts both kinds of registers together, System V counts them separately.
			int position = isWindows ? integers + floats : isFloat ? floats : integers;
			if (isFloat)
			{
				floats++;
			}
			else
			{
				integers++;
			}
			Register[] registers = isWindows ? WindowsIntegers : SystemVIntegers;
			int count = isFloat && !isWindows ? 8 : registers.Length;
			if (position < count)
			{
				return NativeLocation.InRegister(isFloat ? Register.XMM0 + position : registers[position]);
			}
			stack += 8;
			return NativeLocation.OnStack(stack - 8);
		}
	}

	public bool IsPreserved(NativeRegister register)
	{
		return CommonPreserved.Contains(register)
			|| (isWindows && (register == Register.RSI || register == Register.RDI))
			|| (isWindows && register is { IsVector: true, Index: >= 6 });
	}

	private static int GetSize(ManagedType type)
	{
		return type.Width == 0 ? throw new StubException(StubReason.StructValue) : type.Width / 8;
	}
}
