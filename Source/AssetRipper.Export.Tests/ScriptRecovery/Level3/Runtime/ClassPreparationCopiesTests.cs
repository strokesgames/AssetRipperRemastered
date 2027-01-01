using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;
using Functions = AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime.HandmadeLibrary.Functions;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The native compiler of Unity 2019 puts the function that prepares a class into some of its callers.
/// </summary>
internal class ClassPreparationCopiesTests
{
	private const int PrepareClass = 90;
	private const int Lock = 91;
	private const int Unlock = 92;
	private const int Work = 93;
	private const int OtherWork = 94;
	private const int Shared = 160;

	/// <summary>
	/// The place of the lock in the stack frame of <see cref="WriteCopy"/>: the space of the caller for the first argument, and one in the frame.
	/// </summary>
	private const int HomeSpace = 64;
	private const int OwnFrame = 40;

	private readonly HandmadeLibrary library = new(NativePlatform.Windows);
	private readonly ulong lockVariable;

	public ClassPreparationCopiesTests()
	{
		lockVariable = library.Image.AddData();
		foreach (int number in (int[])[Lock, Unlock, Work, OtherWork])
		{
			library.Image.AddFunction(number, c =>
			{
				c.mov(rax, __[rcx + number]);
				c.mov(__[rcx + 8], rax);
				c.ret();
			});
		}
		library.Replace(Functions.SetupClass, c =>
		{
			WriteCopy(c, HomeSpace);
			c.mov(al, 1);
			WriteEnd(c);
		});
	}

	/// <summary>
	/// How code differs from a copy.
	/// </summary>
	internal enum Difference
	{
		None,
		/// <summary>It calls another function.</summary>
		Work,
		/// <summary>It looks at another flag.</summary>
		Flag,
		/// <summary>It has the work done if the flag is set.</summary>
		Condition,
		/// <summary>It hands over something else than the class.</summary>
		Class,
		/// <summary>It uses another lock.</summary>
		Lock,
		/// <summary>It writes into the class.</summary>
		Store,
		/// <summary>It does not give back the lock.</summary>
		Unlock,
	}

	/// <summary>
	/// The function that generated code calls has a copy, and so has one of the two that create something.
	/// </summary>
	[Test]
	[Arguments(false, null, HelperRole.PrepareClass)]
	[Arguments(false, 1, HelperRole.SetUpClass)]
	[Arguments(true, 1, HelperRole.SetUpClass)]
	[Arguments(false, 2, null)]
	public async Task ACopyCountsAsACall(bool isObjectWithCopy, int? result, HelperRole? role)
	{
		library.Replace(isObjectWithCopy ? Functions.NewArray : Functions.NewObject, WriteCreationWithCall);
		library.Replace(isObjectWithCopy ? Functions.NewObject : Functions.NewArray, c => WriteCreationWithCopy(c, Difference.None));

		await Assert.That(FindRole(result, Difference.None)).IsEqualTo(role);
	}

	[Test]
	[Arguments(Difference.Work)]
	[Arguments(Difference.Flag)]
	[Arguments(Difference.Condition)]
	[Arguments(Difference.Class)]
	[Arguments(Difference.Lock)]
	[Arguments(Difference.Store)]
	[Arguments(Difference.Unlock)]
	public async Task OtherCodeIsNoCopy(Difference difference)
	{
		library.Replace(Functions.NewObject, WriteCreationWithCall);
		library.Replace(Functions.NewArray, c => WriteCreationWithCopy(c, Difference.None));

		await Assert.That(FindRole(1, difference)).IsNull();
	}

	/// <summary>
	/// If only one of the two functions that create something prepares the class, nobody knows what that function does.
	/// </summary>
	[Test]
	[Arguments(Difference.Work)]
	[Arguments(Difference.Flag)]
	[Arguments(Difference.Class)]
	[Arguments(Difference.Unlock)]
	public async Task BothWaysToCreateSomethingHaveToAgree(Difference difference)
	{
		library.Replace(Functions.NewObject, WriteCreationWithCall);
		library.Replace(Functions.NewArray, c => WriteCreationWithCopy(c, difference));

		await Assert.That(FindRole(1, Difference.None)).IsNull();
	}

	/// <summary>
	/// Adds the function that generated code calls, which throws if the class is broken, and finds its role.
	/// </summary>
	private HelperRole? FindRole(int? result, Difference difference)
	{
		library.Image.AddFunction(PrepareClass, c =>
		{
			Label isBroken = c.CreateLabel();
			WriteCopy(c, HomeSpace, difference);
			c.test(__byte_ptr[rbx + 303], 32);
			c.jne(isBroken);
			if (result is { } number)
			{
				c.mov(al, (sbyte)number);
			}
			else
			{
				c.mov(rax, rbx);
			}
			WriteEnd(c);
			c.Label(ref isBroken);
			c.mov(ecx, __dword_ptr[rbx + 216]);
			c.call(HandmadeLibrary.AddressOf(Functions.Raise));
			c.int3();
		});
		library.Image.AddManaged(Shared, c =>
		{
			c.sub(rsp, 40);
			c.mov(rcx, rdx);
			c.call(HandmadeLibrary.AddressOf(PrepareClass));
			c.add(rsp, 40);
			c.ret();
		});
		return library.Build().Helpers.Find(HandmadeLibrary.AddressOf(PrepareClass))?.Role;
	}

	private static void WriteCreationWithCall(Assembler c)
	{
		c.push(rbx);
		c.sub(rsp, 48);
		c.mov(rbx, rcx);
		c.call(HandmadeLibrary.AddressOf(Functions.SetupClass));
		c.mov(eax, __dword_ptr[rbx + 248]);
		WriteEnd(c);
	}

	private void WriteCreationWithCopy(Assembler c, Difference difference)
	{
		Label isSmall = c.CreateLabel();
		WriteCopy(c, OwnFrame, difference);
		c.mov(eax, __dword_ptr[rbx + 248]);
		c.cmp(eax, 100);
		c.jb(isSmall);
		c.mov(__[rbx + 248], eax);
		c.Label(ref isSmall);
		WriteEnd(c);
	}

	/// <summary>
	/// Writes the start of a function that prepares the class in its first argument, which is in <c>rbx</c> after that.
	/// </summary>
	private void WriteCopy(Assembler c, int place, Difference difference = Difference.None)
	{
		Label isReady = c.CreateLabel();
		c.push(rbx);
		c.sub(rsp, 48);
		c.mov(rbx, rcx);
		c.test(__byte_ptr[rcx + 302], difference is Difference.Flag ? 8 : 4);
		if (difference is Difference.Condition)
		{
			c.je(isReady);
		}
		else
		{
			c.jne(isReady);
		}
		if (difference is Difference.Store)
		{
			c.mov(__dword_ptr[rbx + 248], 1);
		}
		c.LoadAddress(rcx, difference is Difference.Lock ? lockVariable + 8 : lockVariable);
		c.mov(__[rsp + place], rcx);
		c.call(HandmadeLibrary.AddressOf(Lock));
		c.lea(rdx, __[rsp + place]);
		if (difference is Difference.Class)
		{
			c.mov(rcx, __[rbx + 8]);
		}
		else
		{
			c.mov(rcx, rbx);
		}
		c.call(HandmadeLibrary.AddressOf(difference is Difference.Work ? OtherWork : Work));
		if (difference is not Difference.Unlock)
		{
			c.mov(rcx, __[rsp + place]);
			c.call(HandmadeLibrary.AddressOf(Unlock));
		}
		c.Label(ref isReady);
		c.nop();
	}

	private static void WriteEnd(Assembler c)
	{
		c.add(rsp, 48);
		c.pop(rbx);
		c.ret();
	}
}
