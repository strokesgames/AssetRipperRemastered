using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using static AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime.HandmadeLibrary;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class RuntimeHelpersTests
{
	private static readonly (int Number, HelperRole Role, bool NeverReturns)[] Expected =
	[
		(Functions.InitializeMetadataAndWait, HelperRole.InitializeMetadata, false),
		(Functions.InitializeMetadata, HelperRole.InitializeMetadata, false),
		(Functions.InitializeClassHelper, HelperRole.InitializeClass, false),
		(Functions.InitializeClassInline, HelperRole.InitializeClass, false),
		(Functions.NewObjectHelper, HelperRole.AllocateObject, false),
		(Functions.NewArrayHelper, HelperRole.AllocateArray, false),
		(Functions.BoxHelper, HelperRole.Box, false),
		(Functions.WriteBarrierHelper, HelperRole.WriteBarrier, false),
		(Functions.ThrowNullReference, HelperRole.ThrowNullReference, true),
		(Functions.CheckNull, HelperRole.CheckNull, false),
		(Functions.MemoryBarrier, HelperRole.MemoryBarrier, false),
		(Functions.ResolveInternalCallHelper, HelperRole.ResolveInternalCall, false),
		(Functions.Throw, HelperRole.Throw, true),
		(Functions.ThrowIndexOutOfRange, HelperRole.ThrowIndexOutOfRange, true),
		(Functions.ThrowInvalidCast, HelperRole.ThrowInvalidCast, true),
		(Functions.IsInstance, HelperRole.IsInstance, false),
		(Functions.CastClass, HelperRole.CastClass, false),
		(Functions.IsAssignableFrom, HelperRole.IsAssignableFrom, false),
		(Functions.UnboxHelper, HelperRole.Unbox, false),
		(Functions.GetArrayTypeMismatch, HelperRole.CreateArrayTypeMismatch, false),
	];

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task EveryHelperIsRecognized(NativePlatform platform)
	{
		HandmadeRuntime runtime = new HandmadeLibrary(platform).Build();

		using (Assert.Multiple())
		{
			foreach ((int number, HelperRole role, bool neverReturns) in Expected)
			{
				await Assert.That(runtime.Helpers.Find(AddressOf(number))).IsEqualTo(new RuntimeHelper(AddressOf(number), role, neverReturns)).Because(role.ToString());
			}
			await Assert.That(runtime.Helpers.Find(AddressOf(Functions.Unknown))).IsNull();
		}
	}

	[Test]
	public async Task AllHelpersWithARoleAreListedInOrder()
	{
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows).Build();

		using (Assert.Multiple())
		{
			await Assert.That(runtime.Helpers.GetAll(HelperRole.InitializeClass).Select(h => h.Address))
				.IsEquivalentTo([AddressOf(Functions.InitializeClassHelper), AddressOf(Functions.InitializeClassInline)]);
			await Assert.That(runtime.Helpers.GetAll(HelperRole.ThrowOverflow)).IsEmpty();
		}
	}

	[Test]
	public async Task AFunctionOfAManagedMethodHasNoRole()
	{
		HandmadeLibrary library = new(NativePlatform.Windows);
		library.Image.Managed.Add(AddressOf(Functions.NewObjectHelper));
		HandmadeRuntime runtime = library.Build();

		await Assert.That(runtime.Helpers.Find(AddressOf(Functions.NewObjectHelper))).IsNull();
	}

	[Test]
	public async Task AFunctionThatNoMethodCallsHasNoRole()
	{
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows).Build();

		await Assert.That(runtime.Helpers.Find(AddressOf(Functions.NewObject))).IsNull();
	}

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task AnAllocationThatCanThrowIsNotTakenForAThrowHelper(NativePlatform platform)
	{
		// Allocating can fail with an exception whose name is in the code, but the function returns in general.
		HandmadeLibrary library = new(platform);
		library.Replace(Functions.NewObject, c =>
		{
			Label isFull = c.CreateLabel();
			c.test(rax, rax);
			c.je(isFull);
			c.ret();
			c.Label(ref isFull);
			c.call(AddressOf(Functions.RaiseNullReference));
			c.int3();
		});
		HandmadeRuntime runtime = library.Build();

		await Assert.That(runtime.Helpers.Find(AddressOf(Functions.NewObjectHelper))).IsEqualTo(new RuntimeHelper(AddressOf(Functions.NewObjectHelper), HelperRole.AllocateObject, false));
	}

	/// <summary>
	/// Older versions of the runtime look for the constructor of the exception and call it, with another address for a structure.
	/// </summary>
	[Test]
	public async Task AnExceptionCanBeCreatedWithItsConstructor()
	{
		HelperRole? Find(Action<Assembler> before, bool returnsOther = false)
		{
			return new HandmadeLibrary(NativePlatform.Windows).Replace(Functions.Unknown, c =>
			{
				Label isClass = c.CreateLabel();
				c.push(rbx);
				c.sub(rsp, 32);
				before(c);
				c.call(AddressOf(Functions.GetIndexOutOfRange));
				c.mov(rbx, rax);
				c.mov(rdx, rax);
				c.mov(rcx, __qword_ptr[rax]);
				c.test(__byte_ptr[rcx + 0x12e], 2);
				c.je(isClass);
				c.lea(rdx, __[rbx + 16]);
				c.Label(ref isClass);
				c.call(AddressOf(Functions.SetupClass));
				if (!returnsOther)
				{
					c.mov(rax, rbx);
				}
				c.add(rsp, 32);
				c.pop(rbx);
				c.ret();
			}).Build().Helpers.Find(AddressOf(Functions.Unknown))?.Role;
		}

		using (Assert.Multiple())
		{
			await Assert.That(Find(c => c.nop())).IsEqualTo(HelperRole.CreateIndexOutOfRange);
			await Assert.That(Find(c => c.nop(), true)).IsNull().Because("it returns something else");
			await Assert.That(Find(c => c.mov(__dword_ptr[rcx + 16], 1))).IsNull().Because("it stores something");
		}
	}

	[Test]
	public async Task AReferenceIsExchangedByThreeInstructions()
	{
		static HelperRole? Find(Action<Assembler> body)
		{
			return new HandmadeLibrary(NativePlatform.Windows).Replace(Functions.Unknown, body).Build().Helpers.Find(AddressOf(Functions.Unknown))?.Role;
		}

		static Action<Assembler> Exchange(AssemblerRegister64 expected, AssemblerRegister64 value, int offset = 0, bool isAtomic = true)
		{
			return c =>
			{
				c.mov(rax, expected);
				(isAtomic ? c.@lock : c).cmpxchg(__qword_ptr[rcx + offset], value);
				c.ret();
			};
		}

		using (Assert.Multiple())
		{
			await Assert.That(Find(Exchange(r8, rdx))).IsEqualTo(HelperRole.CompareExchange);
			await Assert.That(Find(Exchange(rdx, r8))).IsNull().Because("the arguments have another order");
			await Assert.That(Find(Exchange(r8, rdx, offset: 8))).IsNull().Because("it changes the place next to the address");
			await Assert.That(Find(Exchange(r8, rdx, isAtomic: false))).IsNull().Because("another thread can come in between");
			await Assert.That(Find(c =>
			{
				c.mov(eax, r8d);
				c.@lock.cmpxchg(__dword_ptr[rcx], edx);
				c.ret();
			})).IsNull().Because("it exchanges a number");
		}
	}

	[Test]
	public async Task TheFunctionThatReadsTheListsOfTheMetadataLoadsThem()
	{
		const int Position = 184;

		HelperRole? Find(int? position, Action<Assembler, ulong, ulong> body)
		{
			HandmadeLibrary library = new(NativePlatform.Windows);
			library.Image.ListPosition = position;
			ulong file = library.Image.AddData();
			ulong header = library.Image.AddData();
			library.Replace(Functions.Unknown, c =>
			{
				c.sub(rsp, 72);
				body(c, file, header);
				c.call(AddressOf(Functions.NewObject));
				c.add(rsp, 72);
				c.ret();
			});
			return library.Build().Helpers.Find(AddressOf(Functions.Unknown))?.Role;
		}

		static Action<Assembler, ulong, ulong> Read(int position = Position, int scale = 8, bool isFirst = true, bool isCalling = false)
		{
			return (c, file, header) =>
			{
				c.LoadGlobal(rax, header);
				c.movsxd(rdx, __dword_ptr[rax + position]);
				c.mov(r8d, isFirst ? ecx : r9d);
				if (isCalling)
				{
					c.call(AddressOf(Functions.NewArray));
				}
				c.LoadGlobal(rcx, file);
				c.add(rcx, rdx);
				c.mov(eax, __dword_ptr[rcx + r8 * scale]);
				c.mov(edx, __dword_ptr[rcx + r8 * scale + 4]);
				c.mov(ecx, eax);
			};
		}

		using (Assert.Multiple())
		{
			await Assert.That(Find(Position, Read())).IsEqualTo(HelperRole.InitializeMethodMetadata);
			await Assert.That(Find(null, Read())).IsNull().Because("the metadata has no lists");
			await Assert.That(Find(Position, Read(position: Position + 8))).IsNull().Because("it reads another table");
			await Assert.That(Find(Position, Read(scale: 4))).IsNull().Because("the entries have another size");
			await Assert.That(Find(Position, Read(isFirst: false))).IsNull().Because("the number is not the first argument");
			await Assert.That(Find(Position, Read(isCalling: true))).IsNull().Because("it does something else before");
			await Assert.That(Find(Position, (c, file, header) =>
			{
				Read()(c, file, header);
				c.LoadGlobal(rcx, file);
				c.xor(edx, edx);
			})).IsNull().Because("it does not use the list");
		}
	}

	/// <summary>
	/// Functions that look like a helper and do something more or something else.
	/// </summary>
	public static IEnumerable<(string Name, int Number, Action<Assembler> Body)> NearMisses()
	{
		yield return ("allocation with a store", Functions.NewObjectHelper, c =>
		{
			c.sub(rsp, 40);
			c.call(AddressOf(Functions.NewObject));
			c.mov(__dword_ptr[rax + 16], 1);
			c.add(rsp, 40);
			c.ret();
		});
		yield return ("allocation of another class", Functions.NewObjectHelper, c =>
		{
			c.mov(rcx, __[rcx + 64]);
			c.jmp(AddressOf(Functions.NewObject));
		});
		yield return ("allocation with a changed result", Functions.NewObjectHelper, c =>
		{
			c.sub(rsp, 40);
			c.call(AddressOf(Functions.NewObject));
			c.add(rax, 16);
			c.add(rsp, 40);
			c.ret();
		});
		yield return ("array of another length", Functions.NewArrayHelper, c =>
		{
			c.lea(edx, __[rdx + 1]);
			c.jmp(AddressOf(Functions.NewArray));
		});
		yield return ("box of another address", Functions.BoxHelper, c =>
		{
			c.add(rdx, 8);
			c.jmp(AddressOf(Functions.BoxValue));
		});
		yield return ("initialization that returns the static fields", Functions.InitializeClassHelper, c =>
		{
			c.push(rbx);
			c.mov(rbx, rcx);
			c.call(AddressOf(Functions.InitializeClass));
			c.mov(rax, __[rbx + 184]);
			c.pop(rbx);
			c.ret();
		});
		yield return ("initialization that looks at another field", Functions.InitializeClassInline, c =>
		{
			c.cmp(__dword_ptr[rcx + 228], 0);
			c.je(AddressOf(Functions.InitializeClassHelper));
			c.ret();
		});
		yield return ("initialization if it has run", Functions.InitializeClassInline, c =>
		{
			c.cmp(__dword_ptr[rcx + 224], 0);
			c.jne(AddressOf(Functions.InitializeClassHelper));
			c.ret();
		});
		yield return ("check of another reference", Functions.CheckNull, c =>
		{
			Label isNull = c.CreateLabel();
			c.test(rdx, rdx);
			c.je(isNull);
			c.ret();
			c.Label(ref isNull);
			c.call(AddressOf(Functions.ThrowNullReference));
			c.int3();
		});
		yield return ("check with another exception", Functions.CheckNull, c =>
		{
			Label isNull = c.CreateLabel();
			c.test(rcx, rcx);
			c.je(isNull);
			c.ret();
			c.Label(ref isNull);
			c.call(AddressOf(Functions.ThrowIndexOutOfRange));
			c.int3();
		});
		yield return ("check that returns a field", Functions.CheckNull, c =>
		{
			Label isNull = c.CreateLabel();
			c.test(rcx, rcx);
			c.je(isNull);
			c.mov(rax, __[rcx + 16]);
			c.ret();
			c.Label(ref isNull);
			c.call(AddressOf(Functions.ThrowNullReference));
			c.int3();
		});
		yield return ("volatile read", Functions.MemoryBarrier, c =>
		{
			c.mfence();
			c.mov(rax, __[rcx]);
			c.ret();
		});
		yield return ("barrier with a store", Functions.MemoryBarrier, c =>
		{
			c.@lock.or(__dword_ptr[rsp], 0);
			c.mov(__dword_ptr[rcx], 0);
			c.ret();
		});
		yield return ("metadata that is not looked at", Functions.InitializeMetadata, c =>
		{
			c.mov(rax, __[rcx]);
			c.ret();
		});
		yield return ("metadata with another bit", Functions.InitializeMetadata, c =>
		{
			Label isReference = c.CreateLabel();
			c.mov(rax, __[rcx]);
			c.test(al, 2);
			c.jne(isReference);
			c.ret();
			c.Label(ref isReference);
			c.jmp(rax);
		});
		yield return ("throwing another object", Functions.Throw, c =>
		{
			c.sub(rsp, 40);
			c.mov(rcx, rdx);
			c.call(AddressOf(Functions.Raise));
			c.int3();
		});
		yield return ("throwing after changing something else", Functions.Throw, c =>
		{
			c.sub(rsp, 40);
			c.mov(__qword_ptr[rdx], 0);
			c.call(AddressOf(Functions.Raise));
			c.int3();
		});
		yield return ("throwing sometimes", Functions.ThrowIndexOutOfRange, c =>
		{
			Label isFine = c.CreateLabel();
			c.cmp(ecx, edx);
			c.jb(isFine);
			c.call(AddressOf(Functions.RaiseNullReference));
			c.int3();
			c.Label(ref isFine);
			c.ret();
		});
		yield return ("throwing after a store", Functions.ThrowNullReference, c =>
		{
			c.sub(rsp, 40);
			c.mov(__dword_ptr[rcx + 16], 0);
			c.call(AddressOf(Functions.RaiseNullReference));
			c.int3();
		});
		yield return ("throwing after calling a method", Functions.ThrowNullReference, c =>
		{
			c.sub(rsp, 40);
			c.call(AddressOf(Functions.FirstMethod));
			c.call(AddressOf(Functions.RaiseNullReference));
			c.int3();
		});
		yield return ("throwing after changing a variable of the caller", Functions.ThrowNullReference, c =>
		{
			c.mov(__dword_ptr[rsp + 64], 1);
			c.call(AddressOf(Functions.RaiseNullReference));
			c.int3();
		});
		yield return ("throwing after passing on a variable of the caller", Functions.ThrowNullReference, c =>
		{
			c.lea(rcx, __[rsp + 64]);
			c.call(AddressOf(Functions.NewObject));
			c.call(AddressOf(Functions.RaiseNullReference));
			c.int3();
		});
		yield return ("throwing after calling a helper", Functions.ThrowIndexOutOfRange, c =>
		{
			c.sub(rsp, 40);
			c.call(AddressOf(Functions.InitializeClassHelper));
			c.call(AddressOf(Functions.GetIndexOutOfRange));
			c.mov(rcx, rax);
			c.call(AddressOf(Functions.Raise));
			c.int3();
		});
		yield return ("barrier for another address", Functions.WriteBarrierHelper, c =>
		{
			c.add(rcx, 8);
			c.jmp(AddressOf(Functions.WriteBarrier));
		});
		yield return ("type test that asks the other way round", Functions.IsInstance, c => WriteTypeTest(c, true, false, false));
		yield return ("type test with the opposite answer", Functions.IsInstance, c => WriteTypeTest(c, false, true, false));
		yield return ("type test with a store", Functions.IsInstance, c => WriteTypeTest(c, false, false, true));
		yield return ("creation of an exception after a store", Functions.GetArrayTypeMismatch, c =>
		{
			c.mov(__qword_ptr[rcx + 16], rdx);
			c.jmp(AddressOf(Functions.GetInvalidCast));
		});
		yield return ("creation of another exception", Functions.GetArrayTypeMismatch, c => c.jmp(AddressOf(Functions.GetInvalidCast)));
		yield return ("cast that throws something else", Functions.CastClass, c => WriteCast(c, Functions.IsInstance, Functions.ThrowIndexOutOfRange));
		yield return ("cast that asks another function", Functions.CastClass, c => WriteCast(c, Functions.NewObject, Functions.ThrowInvalidCast));
		yield return ("lookup that returns nothing", Functions.ResolveInternalCallHelper, c =>
		{
			c.sub(rsp, 40);
			c.call(AddressOf(Functions.ResolveInternalCall));
			c.xor(eax, eax);
			c.add(rsp, 40);
			c.ret();
		});
	}

	/// <summary>
	/// The compiler knows that the function which clears a field does not use <c>rax</c>, so it leaves the exception there.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AnExceptionCanStayInARegisterOverACall(bool isKept)
	{
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows)
			.Replace(Functions.Unknown, c =>
			{
				if (!isKept)
				{
					c.mov(eax, 1);
				}
				c.mov(__qword_ptr[rcx], 0);
				c.ret();
			})
			.Replace(Functions.Throw, c =>
			{
				c.sub(rsp, 40);
				c.mov(rax, rcx);
				c.add(rcx, 56);
				c.call(AddressOf(Functions.Unknown));
				c.lea(rcx, __[rax + 64]);
				c.call(AddressOf(Functions.Unknown));
				c.mov(rcx, rax);
				c.call(AddressOf(Functions.Raise));
				c.int3();
			})
			.Build();

		await Assert.That(runtime.Helpers.Find(AddressOf(Functions.Throw))?.Role).IsEqualTo(isKept ? HelperRole.Throw : null);
		await Assert.That(runtime.Helpers.Find(AddressOf(Functions.ThrowInvalidCast))?.Role).IsEqualTo(isKept ? HelperRole.ThrowInvalidCast : null);
	}

	[Test]
	public async Task TheSimplestTypeTestIsRecognizedToo()
	{
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows).Replace(Functions.IsInstance, c => WriteTypeTest(c, false, false, false)).Build();

		await Assert.That(runtime.Helpers.Find(AddressOf(Functions.IsInstance))?.Role).IsEqualTo(HelperRole.IsInstance);
	}

	private static void WriteTypeTest(Assembler c, bool isReversed, bool isInverted, bool hasStore)
	{
		Label isNothing = c.CreateLabel();
		c.push(rbx);
		c.sub(rsp, 32);
		c.mov(rbx, rcx);
		c.test(rcx, rcx);
		c.je(isNothing);
		c.mov(rax, __[rcx]);
		if (hasStore)
		{
			c.mov(__qword_ptr[rcx + 8], 0);
		}
		if (isReversed)
		{
			c.mov(rcx, rax);
		}
		else
		{
			c.mov(rcx, rdx);
			c.mov(rdx, rax);
		}
		c.call(AddressOf(Functions.IsAssignableFrom));
		c.test(al, al);
		if (isInverted)
		{
			c.jne(isNothing);
		}
		else
		{
			c.je(isNothing);
		}
		c.mov(rax, rbx);
		c.add(rsp, 32);
		c.pop(rbx);
		c.ret();
		c.Label(ref isNothing);
		c.xor(eax, eax);
		c.add(rsp, 32);
		c.pop(rbx);
		c.ret();
	}

	private static void WriteCast(Assembler c, int test, int exception)
	{
		Label isNull = c.CreateLabel();
		Label isWrong = c.CreateLabel();
		c.sub(rsp, 40);
		c.test(rcx, rcx);
		c.je(isNull);
		c.call(AddressOf(test));
		c.test(rax, rax);
		c.je(isWrong);
		c.add(rsp, 40);
		c.ret();
		c.Label(ref isNull);
		c.xor(eax, eax);
		c.add(rsp, 40);
		c.ret();
		c.Label(ref isWrong);
		c.call(AddressOf(exception));
		c.int3();
	}

	[Test]
	[MethodDataSource(nameof(NearMisses))]
	public async Task AFunctionThatDoesMoreHasNoRole(string name, int number, Action<Assembler> body)
	{
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows).Replace(number, body).Build();

		await Assert.That(runtime.Helpers.Find(AddressOf(number))).IsNull().Because(name);
	}

	[Test]
	public async Task PreparingALocalVariableDoesNotHideAnException()
	{
		// The runtime can pass a text to the function that throws, which is built on the stack first.
		HandmadeLibrary library = new(NativePlatform.Windows);
		ulong constructor = library.Image.AddFunction(210, c =>
		{
			c.xor(eax, eax);
			c.mov(__[rcx], rax);
			c.mov(__[rcx + 8], rax);
			c.mov(rax, rcx);
			c.ret();
		});
		library.Replace(Functions.ThrowNullReference, c =>
		{
			c.sub(rsp, 56);
			c.lea(rcx, __[rsp + 32]);
			c.call(constructor);
			c.mov(rcx, rax);
			c.call(AddressOf(Functions.RaiseNullReference));
			c.int3();
		});

		await Assert.That(library.Build().Helpers.Find(AddressOf(Functions.ThrowNullReference))?.Role).IsEqualTo(HelperRole.ThrowNullReference);
	}

	[Test]
	public async Task AClassInitializationWithoutAProvenOffsetHasNoRole()
	{
		// The field is where the code says, but not where the version of Unity has it.
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows).Move(RuntimeOffset.ClassConstructorFinished, 240).Build();

		using (Assert.Multiple())
		{
			await Assert.That(runtime.Helpers.Find(AddressOf(Functions.InitializeClassInline))).IsNull();
			await Assert.That(runtime.Helpers.Find(AddressOf(Functions.InitializeClassHelper))?.Role).IsEqualTo(HelperRole.InitializeClass);
		}
	}

	[Test]
	public async Task CallersThatPassSomethingElseDisproveARole()
	{
		HandmadeLibrary library = new(NativePlatform.Windows);
		ulong text = library.Image.AddSlot(MetadataUsageKind.String, 3);
		library.Image.AddManaged(200, c =>
		{
			c.LoadGlobal(rcx, text);
			c.jmp(AddressOf(Functions.NewObjectHelper));
		});
		library.Image.AddManaged(201, c =>
		{
			c.LoadAddress(rcx, text + 4);
			c.jmp(AddressOf(Functions.InitializeMetadata));
		});
		HandmadeRuntime runtime = library.Build();

		using (Assert.Multiple())
		{
			await Assert.That(runtime.Helpers.Find(AddressOf(Functions.NewObjectHelper))).IsNull().Because("a string is no class");
			await Assert.That(runtime.Helpers.Find(AddressOf(Functions.InitializeMetadata))).IsNull().Because("there is no slot at this address");
			await Assert.That(runtime.Helpers.Find(AddressOf(Functions.InitializeMetadataAndWait))).IsNotNull();
		}
	}

	[Test]
	public async Task WithoutTheExportedNameThereIsNoRole()
	{
		HandmadeRuntime runtime = new HandmadeLibrary(NativePlatform.Windows).RemoveExport("il2cpp_object_new").RemoveExport("il2cpp_raise_exception").Build();

		using (Assert.Multiple())
		{
			await Assert.That(runtime.Helpers.Find(AddressOf(Functions.NewObjectHelper))).IsNull();
			await Assert.That(runtime.Helpers.Find(AddressOf(Functions.ThrowNullReference))).IsNull();
			await Assert.That(runtime.Helpers.Find(AddressOf(Functions.BoxHelper))).IsNotNull();
		}
	}

	[Test]
	public async Task ImportedFunctionsAreKnownByName()
	{
		HandmadeLibrary library = new(NativePlatform.SystemV);
		(string Name, HelperRole? Role)[] imports = [("memcpy", HelperRole.CopyMemory), ("memset", HelperRole.FillMemory), ("fmodf", HelperRole.ComputeNumber), ("sin", HelperRole.ComputeNumber), ("__stack_chk_fail", HelperRole.StackCheckFailed), ("puts", null)];
		for (int i = 0; i < imports.Length; i++)
		{
			ulong pointer = library.Image.AddImport(imports[i].Name);
			ulong stub = library.Image.AddFunction(210 + i, c => c.JumpThrough(pointer));
			library.Image.AddManaged(220 + i, c => c.jmp(stub));
		}
		HandmadeRuntime runtime = library.Build();

		using (Assert.Multiple())
		{
			for (int i = 0; i < imports.Length; i++)
			{
				RuntimeHelper? helper = runtime.Helpers.Find(AddressOf(210 + i));
				await Assert.That(helper?.Role).IsEqualTo(imports[i].Role).Because(imports[i].Name);
				await Assert.That(helper?.NeverReturns ?? false).IsEqualTo(imports[i].Name == "__stack_chk_fail");
			}
		}
	}

	[Test]
	public async Task TheStackProbeOfTheMicrosoftLibraryIsRecognized()
	{
		HandmadeLibrary library = new(NativePlatform.Windows);
		ulong probe = library.Image.AddFunction(210, c => WriteStackProbe(c, r11));
		ulong other = library.Image.AddFunction(211, c => WriteStackProbe(c, r9));
		library.Image.AddManaged(220, c => c.jmp(probe));
		library.Image.AddManaged(221, c => c.jmp(other));
		HandmadeRuntime runtime = library.Build();

		using (Assert.Multiple())
		{
			await Assert.That(runtime.Helpers.Find(probe)?.Role).IsEqualTo(HelperRole.ProbeStack);
			await Assert.That(runtime.Helpers.Find(other)).IsNull().Because("it changes a register that the caller does not expect");
		}
	}

	private static void WriteStackProbe(Assembler c, AssemblerRegister64 limit)
	{
		Label isDone = c.CreateLabel();
		Label next = c.CreateLabel();
		c.sub(rsp, 16);
		c.mov(__[rsp], r10);
		c.mov(__[rsp + 8], r11);
		c.xor(r11, r11);
		c.lea(r10, __[rsp + 24]);
		c.sub(r10, rax);
		c.cmovb(r10, r11);
		c.mov(limit, __qword_ptr.gs[0x10]);
		c.cmp(r10, limit);
		c.jae(isDone);
		c.and(r10w, 0xF000);
		c.Label(ref next);
		c.lea(limit, __[limit - 0x1000]);
		c.mov(__byte_ptr[limit], 0);
		c.cmp(r10, limit);
		c.jne(next);
		c.Label(ref isDone);
		c.mov(r10, __[rsp]);
		c.mov(r11, __[rsp + 8]);
		c.add(rsp, 16);
		c.ret();
	}
}
