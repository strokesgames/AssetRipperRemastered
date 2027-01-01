using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Lifts hand-written machine code of methods of the <see cref="SampleGame"/>.
/// </summary>
internal sealed class LifterHarness
{
	/// <summary>
	/// An address that no method of the <see cref="SampleBinary"/> uses.
	/// </summary>
	private const ulong CodeAddress = 0x180004000;

	public SampleGame Game { get; } = new();

	public SampleBinary Binary { get; }

	/// <summary>
	/// What the code finds in the runtime generic contexts.
	/// </summary>
	public HandmadeContexts Contexts { get; } = new();

	/// <summary>
	/// What the lifter gets to know. A test can replace a part.
	/// </summary>
	public LifterServices Services { get; set; }

	/// <summary>
	/// The extent of the functions, if it is not that of the methods in the <see cref="SampleBinary"/>.
	/// </summary>
	public IUnwindTable? UnwindTable { get; set; }

	/// <summary>
	/// The methods that never throw an exception.
	/// </summary>
	public HashSet<ManagedMethod> QuietMethods { get; } = [];

	/// <summary>
	/// The factory of the next method that is lifted.
	/// </summary>
	public TermFactory Terms { get; set; } = new(EngineLimits.Default);

	/// <summary>
	/// The register of the first integer argument.
	/// </summary>
	public AssemblerRegister64 First => Binary.Platform is NativePlatform.Windows ? rcx : rdi;

	public LifterHarness(NativePlatform platform)
	{
		Binary = new SampleBinary(Game, platform);
		ICallingConvention convention = platform is NativePlatform.Arm64 ? new Arm64CallingConvention(Game.Model, new SampleTypeLayout(Game.Model), _ => false) : new SampleCallingConvention(platform);
		Services = new LifterServices(Game.Model, Binary, Binary, Binary, Binary, Binary, new SampleTypeLayout(Game.Model), convention, new SoleOwnerResolver(Binary, convention), Contexts);
	}

	/// <summary>
	/// Passes arguments in another way.
	/// </summary>
	public void UseConvention(ICallingConvention convention)
	{
		Services = Services with { Convention = convention, Resolver = new SoleOwnerResolver(Binary, convention) };
	}

	/// <summary>
	/// Lifts the code that the binary has for a method.
	/// </summary>
	public LiftedMethod Lift(ManagedMethod method)
	{
		return new MethodLifter(Services, new SampleUnwindTable(Binary), EngineLimits.Default).Lift(method, Binary.Read(Binary.GetAddress(method)!.Value), Terms);
	}

	/// <summary>
	/// Lifts other code for a method.
	/// </summary>
	/// <param name="type">The name of the type.</param>
	/// <param name="name">The name of the method.</param>
	/// <param name="assemble">Writes the code.</param>
	/// <param name="isReadable">Whether the code can also be read as data.</param>
	public LiftedMethod Lift(string type, string name, Action<Assembler> assemble, bool isReadable = false)
	{
		return Lift(Game.FindMethod(type, name), assemble, isReadable);
	}

	/// <inheritdoc cref="Lift(string, string, Action{Assembler}, bool)"/>
	/// <param name="method">The method.</param>
	public LiftedMethod Lift(ManagedMethod method, Action<Assembler> assemble, bool isReadable = false)
	{
		Assembler assembler = new(64);
		assemble(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), CodeAddress);
		MethodCode code = new(CodeAddress, [new CodeRange(CodeAddress, (uint)stream.Length)], [[.. stream.ToArray()]], true);
		LifterServices services = Services;
		if (isReadable)
		{
			SyntheticImage image = new(Binary.Platform, Binary.BaseAddress);
			image.Add(CodeAddress, stream.ToArray(), true);
			services = services with { Image = image };
		}
		LiftedMethod lifted = new MethodLifter(services, UnwindTable ?? new SampleUnwindTable(Binary), EngineLimits.Default).Lift(method, code, Terms);
		return LiftedMethodValidator.FindProblem(lifted) is { } problem ? throw new InvalidOperationException(problem) : lifted;
	}

	/// <summary>
	/// Lifts code with exception handlers for a method, in the form of the compilers for Linux and Android.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="assemble">
	/// Writes the code and returns the ranges: the labels of the first instruction, of the one behind the last one, and of the handler, or
	/// null if an exception leaves the method.
	/// </param>
	public LiftedMethod LiftWithHandlers(ManagedMethod method, Func<Assembler, (Label Start, Label End, Label? Handler)[]> assemble)
	{
		Assembler assembler = new(64);
		(Label Start, Label End, Label? Handler)[] ranges = assemble(assembler);
		using MemoryStream stream = new();
		AssemblerResult result = assembler.Assemble(new StreamCodeWriter(stream), CodeAddress, BlockEncoderOptions.ReturnNewInstructionOffsets);
		ulong[] pads = [.. ranges.Where(r => r.Handler is not null).Select(r => result.GetLabelRIP(r.Handler!.Value)).Distinct()];
		FunctionHandlers handlers = new([.. pads.Select((p, i) => new NativeHandler(i, p, 1, null))], [],
			ranges.Select(r => new ProtectedRange(result.GetLabelRIP(r.Start), result.GetLabelRIP(r.End), r.Handler is { } pad ? Array.IndexOf(pads, result.GetLabelRIP(pad)) : ProtectedRange.None)), false);
		MethodCode code = new(CodeAddress, [new CodeRange(CodeAddress, (uint)stream.Length)], [[.. stream.ToArray()]], true) { Handlers = handlers };
		MethodLifter lifter = new(Services, UnwindTable ?? new SampleUnwindTable(Binary), EngineLimits.Default) { NeverThrows = QuietMethods.Contains };
		LiftedMethod lifted = lifter.Lift(method, code, Terms);
		return LiftedMethodValidator.FindProblem(lifted) is { } problem ? throw new InvalidOperationException(problem) : lifted;
	}

	/// <summary>
	/// Lifts code with one exception handler that is a function of its own, in the form of the compiler for Windows. The handler returns the
	/// address where the method goes on.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="catchObject">Where the handler finds the address of the exception, from the stack pointer behind the start of the method.</param>
	/// <param name="frameRegister">The register that the method uses for its frame, and what it is ahead of the stack pointer.</param>
	/// <param name="assemble">
	/// Writes the code, that of the handler behind everything else. It returns the labels of the first protected instruction, of the one behind
	/// the last one, of the handler, and of the place where the method goes on.
	/// </param>
	/// <param name="hasCopies">Whether the exception gets its own copy of the code in any case, and not only if nothing else works.</param>
	public LiftedMethod LiftWithSeparateHandler(ManagedMethod method, int catchObject, (int Register, int Offset)? frameRegister, Func<Assembler, (Label Start, Label End, Label Handler, Label Next)> assemble, bool hasCopies = false)
	{
		Assembler assembler = new(64);
		(Label start, Label end, Label handler, Label next) = assemble(assembler);
		using MemoryStream stream = new();
		AssemblerResult result = assembler.Assemble(new StreamCodeWriter(stream), CodeAddress, BlockEncoderOptions.ReturnNewInstructionOffsets);
		byte[] bytes = stream.ToArray();
		int length = (int)(result.GetLabelRIP(handler) - CodeAddress);
		ulong distance = HandlerDistances.Get(0);
		CodeRange body = new(CodeAddress, (uint)length);
		CodeRange separate = new(body.End, (uint)(bytes.Length - length));
		FunctionHandlers handlers = new([new NativeHandler(0, separate.Start + distance, 0, new SeparateHandler(catchObject, frameRegister, [result.GetLabelRIP(next)], false))],
			[new HandlerPart(separate, distance, [.. bytes[length..]])],
			[
				new ProtectedRange(body.Start, result.GetLabelRIP(start), ProtectedRange.None),
				new ProtectedRange(result.GetLabelRIP(start), result.GetLabelRIP(end), 0),
				new ProtectedRange(result.GetLabelRIP(end), body.End, ProtectedRange.None),
				new ProtectedRange(separate.Start + distance, separate.End + distance, ProtectedRange.None),
			], true);
		MethodCode code = new(CodeAddress, [body], [[.. bytes[..length]]], true) { Handlers = handlers };
		MethodLifter lifter = new(Services, UnwindTable ?? new SampleUnwindTable(Binary), EngineLimits.Default);
		LiftedMethod lifted = hasCopies ? lifter.TryLiftSeparated(method, code, Terms)! : lifter.Lift(method, code, Terms);
		return LiftedMethodValidator.FindProblem(lifted) is { } problem ? throw new InvalidOperationException(problem) : lifted;
	}

	/// <summary>
	/// Lifts ARM64 code for a method.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="assemble">Writes the code.</param>
	/// <param name="getHandlers">Returns the handlers of the code, or null if there are none.</param>
	public LiftedMethod LiftArm64(ManagedMethod method, Action<Arm64Assembler> assemble, Func<Arm64Assembler, FunctionHandlers>? getHandlers = null)
	{
		Arm64Assembler assembler = new(CodeAddress);
		assemble(assembler);
		byte[] bytes = assembler.ToArray();
		MethodCode code = new(CodeAddress, [new CodeRange(CodeAddress, (uint)bytes.Length)], [[.. bytes]], true, NativeProcessor.Arm64) { Handlers = getHandlers?.Invoke(assembler) };
		LiftedMethod lifted = new MethodLifter(Services, UnwindTable ?? new SampleUnwindTable(Binary), EngineLimits.Default).Lift(method, code, Terms);
		return LiftedMethodValidator.FindProblem(lifted) is { } problem ? throw new InvalidOperationException(problem) : lifted;
	}

	/// <summary>
	/// The reason why ARM64 code is refused, or null if it is lifted.
	/// </summary>
	public StubReason? FindArm64Reason(ManagedMethod method, Action<Arm64Assembler> assemble)
	{
		try
		{
			LiftArm64(method, assemble);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	/// <summary>
	/// Replaces the image by one that only has some code at an address, for example of a helper.
	/// </summary>
	public void SetImageCode(ulong address, Action<Assembler> assemble)
	{
		Assembler assembler = new(64);
		assemble(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), address);
		SyntheticImage image = new(Binary.Platform, Binary.BaseAddress);
		image.Add(address, stream.ToArray(), true);
		Services = Services with { Image = image };
	}

	/// <summary>
	/// Adds a static method to the class <c>Unit</c>.
	/// </summary>
	public ManagedMethod AddStaticMethod(string name, ManagedType? returnType, params ManagedType[] parameters)
	{
		MethodSignature signature = MethodSignature.CreateStatic(returnType?.Signature ?? Game.Scripts.CorLibTypeFactory.Void, parameters.Select(p => p.Signature));
		MethodDefinition method = new(name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, signature);
		Game.Unit.Definition!.Methods.Add(method);
		return Game.Model.GetManagedMethod(method);
	}

	/// <summary>
	/// The reason why code is refused, or null if it is lifted.
	/// </summary>
	public StubReason? FindReason(string type, string name, Action<Assembler> assemble)
	{
		return FindReason(Game.FindMethod(type, name), assemble);
	}

	/// <inheritdoc cref="FindReason(string, string, Action{Assembler})"/>
	public StubReason? FindReason(ManagedMethod method, Action<Assembler> assemble)
	{
		try
		{
			Lift(method, assemble);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	/// <summary>
	/// The address of the first instruction, which a jump leads to that starts the method again.
	/// </summary>
	public static ulong Start => CodeAddress;

	/// <summary>
	/// A global variable, which code reaches relative to itself.
	/// </summary>
	public static MemoryOperand Global(ulong address)
	{
		return new MemoryOperand(Register.RIP, (long)address, 8);
	}

	/// <summary>
	/// Loads a global variable or a metadata slot.
	/// </summary>
	public static void LoadGlobal(Assembler assembler, AssemblerRegister64 register, ulong address)
	{
		assembler.AddInstruction(Instruction.Create(Code.Mov_r64_rm64, register, Global(address)));
	}

	/// <summary>
	/// Writes a metadata guard for some slots.
	/// </summary>
	/// <param name="assembler">Where to write.</param>
	/// <param name="contents">What is in the slots.</param>
	/// <param name="more">Writes further code into the guard.</param>
	public void LoadMetadata(Assembler assembler, object[] contents, Action? more = null)
	{
		Label loaded = assembler.CreateLabel();
		assembler.AddInstruction(Instruction.Create(Code.Cmp_rm8_imm8, Global(Binary.GuardFlag), 0));
		assembler.jne(loaded);
		foreach (object content in contents)
		{
			assembler.AddInstruction(Instruction.Create(Code.Lea_r64_m, First, Global(Binary.GetSlot(content))));
			assembler.call(Binary.GetHelper(HelperRole.InitializeMetadata));
		}
		more?.Invoke();
		assembler.AddInstruction(Instruction.Create(Code.Mov_rm8_imm8, Global(Binary.GuardFlag), 1));
		assembler.Label(ref loaded);
	}

	/// <summary>
	/// The unwind information that the methods of the binary would have.
	/// </summary>
	private sealed class SampleUnwindTable(SampleBinary binary) : IUnwindTable
	{
		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			entry = binary.GetOwners(address).IsEmpty ? null : new UnwindEntry(binary.Read(address).Ranges, false);
			return entry is null ? UnwindLookup.Missing : UnwindLookup.Found;
		}
	}

	/// <summary>
	/// Takes the only method at an address and does not look at anything else.
	/// </summary>
	private sealed class SoleOwnerResolver(IGameMethods methods, ICallingConvention convention) : ICalleeResolver
	{
		public CalleeResolution Resolve(CallSite site)
		{
			ManagedMethod method = methods.GetOwners(site.Target).Single();
			ImmutableArray<Term> arguments = site.Arguments.Read(convention.GetPlacement(method)) ?? throw new StubException(StubReason.NoMatchingCallee);
			return new CalleeResolution(method, arguments, CalleeEvidence.SoleOwner);
		}
	}
}
