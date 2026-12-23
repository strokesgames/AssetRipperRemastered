using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;
using Functions = AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime.HandmadeLibrary.Functions;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Where the runtime generic contexts are and which functions make them is only visible in shared code.
/// </summary>
internal class GenericContextEvidenceTests
{
	private const int PrepareClass = 90;
	private const int PrepareMethod = 91;
	private const int InflateMethod = 92;
	private const int FirstShared = 160;
	private const int ClassContext = 192;
	private const int MethodContext = 56;
	private const int MethodClass = 32;

	private readonly HandmadeLibrary library = new(NativePlatform.Windows);

	[Test]
	public async Task SharedCodeProvesTheOffsetsOfTheContexts()
	{
		AddShared(3, MethodContext, true);
		HandmadeRuntime runtime = library.Build();

		using (Assert.Multiple())
		{
			await Assert.That(runtime.Layout.GetStatus(RuntimeOffset.ClassRuntimeGenericContext)).IsEqualTo(RuntimeOffsetStatus.Proven);
			await Assert.That(runtime.Layout.GetStatus(RuntimeOffset.MethodRuntimeGenericContext)).IsEqualTo(RuntimeOffsetStatus.Proven);
		}
	}

	[Test]
	public async Task AContextAtAnotherPlaceIsContradicted()
	{
		AddShared(3, MethodContext + 8, true);

		await Assert.That(library.Build().Layout.GetStatus(RuntimeOffset.MethodRuntimeGenericContext)).IsEqualTo(RuntimeOffsetStatus.Contradicted);
	}

	/// <summary>
	/// Usually the function hands over the method to another one. If the native compiler has put that one there, only the callers can tell.
	/// </summary>
	[Test]
	[Arguments(true, true, true)]
	[Arguments(true, false, false)]
	[Arguments(false, true, true)]
	public async Task TheFunctionThatMakesAContextIsOnlyCalledIfThereIsNone(bool isPassedOn, bool isTested, bool isFound)
	{
		AddShared(4, MethodContext, isTested);
		AddMethodPreparation(isPassedOn);

		await Assert.That(library.Build().Helpers.Find(HandmadeLibrary.AddressOf(PrepareMethod))?.Role is HelperRole.PrepareMethod).IsEqualTo(isFound);
	}

	/// <summary>
	/// What creates an object and an array has to prepare the class first, and both do it with the same function.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AClassIsPreparedByTheFunctionThatComesFirstWhenSomethingIsCreated(bool isSame)
	{
		library.Replace(Functions.NewObject, c => WriteCreation(c, Functions.SetupClass));
		library.Replace(Functions.NewArray, c => WriteCreation(c, isSame ? Functions.SetupClass : Functions.IsAssignableFrom));
		library.Image.AddFunction(PrepareClass, c =>
		{
			Label isBroken = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 32);
			c.mov(rbx, rcx);
			c.call(HandmadeLibrary.AddressOf(Functions.SetupClass));
			c.cmp(__dword_ptr[rbx + 216], 0);
			c.jne(isBroken);
			c.mov(rax, rbx);
			c.add(rsp, 32);
			c.pop(rbx);
			c.ret();
			c.Label(ref isBroken);
			c.mov(ecx, __dword_ptr[rbx + 216]);
			c.call(HandmadeLibrary.AddressOf(Functions.Raise));
			c.int3();
		});
		library.Image.AddManaged(FirstShared, c =>
		{
			c.sub(rsp, 40);
			c.mov(rcx, rdx);
			c.call(HandmadeLibrary.AddressOf(PrepareClass));
			c.add(rsp, 40);
			c.ret();
		});

		await Assert.That(library.Build().Helpers.Find(HandmadeLibrary.AddressOf(PrepareClass))?.Role).IsEqualTo(isSame ? HelperRole.PrepareClass : null);
	}

	private static void WriteCreation(Assembler c, int preparation)
	{
		c.push(rbx);
		c.sub(rsp, 32);
		c.mov(rbx, rcx);
		c.call(HandmadeLibrary.AddressOf(preparation));
		c.mov(eax, __dword_ptr[rbx + 248]);
		c.add(rsp, 32);
		c.pop(rbx);
		c.ret();
	}

	private void AddMethodPreparation(bool isPassedOn)
	{
		library.Image.AddFunction(InflateMethod, c =>
		{
			c.mov(rax, __[rcx + 64]);
			c.ret();
		});
		library.Image.AddFunction(PrepareMethod, c =>
		{
			c.push(rbx);
			c.sub(rsp, 32);
			c.mov(rbx, rcx);
			c.call(HandmadeLibrary.AddressOf(InflateMethod));
			if (!isPassedOn)
			{
				c.mov(__[rbx + MethodContext], rax);
			}
			c.mov(rax, rbx);
			c.add(rsp, 32);
			c.pop(rbx);
			c.ret();
		});
	}

	/// <summary>
	/// Adds methods that use the context of their class and their own one.
	/// </summary>
	private void AddShared(int count, int methodContext, bool isTested)
	{
		for (int i = 0; i < count; i++)
		{
			library.Image.MethodInfos.Add(library.Image.AddManaged(FirstShared + i, c =>
			{
				Label isReady = c.CreateLabel();
				c.push(rbx);
				c.sub(rsp, 32);
				c.mov(rbx, rdx);
				if (isTested)
				{
					c.cmp(__qword_ptr[rdx + methodContext], 0);
					c.jne(isReady);
				}
				c.mov(rcx, rdx);
				c.call(HandmadeLibrary.AddressOf(PrepareMethod));
				c.Label(ref isReady);
				c.mov(rax, __[rbx + methodContext]);
				c.mov(rax, __[rax + 8]);
				c.mov(rcx, __[rbx + MethodClass]);
				c.mov(rcx, __[rcx + ClassContext]);
				c.mov(rcx, __[rcx + 16]);
				c.add(rsp, 32);
				c.pop(rbx);
				c.ret();
			}), Register.RDX);
		}
	}
}
