using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Primitives;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// A very small copy of the IL2CPP runtime with the functions that generated code calls, and a few methods that call them.
/// </summary>
/// <remarks>
/// The functions have the shape that compilers give them, but none is copied from a build. A test replaces a function or moves a field to see
/// what changes.
/// </remarks>
internal sealed class HandmadeLibrary
{
	private readonly Dictionary<int, Action<Assembler>> replacements = [];
	private readonly Dictionary<RuntimeOffset, int> offsets;
	private readonly HashSet<string> removedExports = [];

	/// <summary>
	/// The platform.
	/// </summary>
	public NativePlatform Platform { get; }

	/// <summary>
	/// The image, which is complete after <see cref="Build"/>.
	/// </summary>
	public HandmadeImage Image { get; }

	public HandmadeLibrary(NativePlatform platform)
	{
		Platform = platform;
		Image = new HandmadeImage(platform);
		offsets = new Dictionary<RuntimeOffset, int>(RuntimeLayoutTable.Get(new UnityVersion(2022, 3)));
	}

	/// <summary>
	/// The functions by the number in the image. Those of the runtime come first, then those that generated code calls, then methods.
	/// </summary>
	public static class Functions
	{
		public const int NewObject = 1;
		public const int NewArray = 2;
		public const int BoxValue = 3;
		public const int InitializeClass = 4;
		public const int Raise = 5;
		public const int ResolveInternalCall = 6;
		public const int WriteBarrier = 7;
		public const int StoreReference = 8;
		public const int CreateException = 9;
		public const int GetNullReference = 10;
		public const int RaiseNullReference = 11;
		public const int GetIndexOutOfRange = 12;
		public const int GetInvalidCast = 13;
		public const int SetupClass = 14;
		public const int IsAssignableFrom = 15;
		public const int UnboxObject = 16;
		public const int GetArrayTypeMismatch = 17;
		public const int FirstExport = 20;

		public const int InitializeMetadataAndWait = 60;
		public const int InitializeMetadata = 61;
		public const int InitializeClassHelper = 62;
		public const int InitializeClassInline = 63;
		public const int NewObjectHelper = 64;
		public const int NewArrayHelper = 65;
		public const int BoxHelper = 66;
		public const int WriteBarrierHelper = 67;
		public const int ThrowNullReference = 68;
		public const int CheckNull = 69;
		public const int MemoryBarrier = 70;
		public const int ResolveInternalCallHelper = 71;
		public const int Throw = 72;
		public const int ThrowIndexOutOfRange = 73;
		public const int ThrowInvalidCast = 74;
		public const int Unknown = 75;
		public const int IsInstance = 76;
		public const int CastClass = 77;
		public const int UnboxHelper = 78;

		public const int FirstMethod = 100;
	}

	/// <summary>
	/// Gives a function another body.
	/// </summary>
	public HandmadeLibrary Replace(int number, Action<Assembler> body)
	{
		replacements.Add(number, body);
		return this;
	}

	/// <summary>
	/// Moves a field, so that the code no longer fits the version of Unity.
	/// </summary>
	public HandmadeLibrary Move(RuntimeOffset offset, int value)
	{
		offsets[offset] = value;
		return this;
	}

	/// <summary>
	/// Leaves out an exported name.
	/// </summary>
	public HandmadeLibrary RemoveExport(string name)
	{
		removedExports.Add(name);
		return this;
	}

	/// <summary>
	/// The address of a function.
	/// </summary>
	public static ulong AddressOf(int number)
	{
		return HandmadeImage.GetFunction(number);
	}

	/// <summary>
	/// Adds all functions and finds out about them what it can.
	/// </summary>
	public HandmadeRuntime Build()
	{
		AddRuntime();
		AddExports();
		AddHelpers();
		AddMethods();
		return new HandmadeRuntime(Image);
	}

	private void AddRuntime()
	{
		(AssemblerRegister64 first, AssemblerRegister64 second, AssemblerRegister64 third, AssemblerRegister64 _) = Image.Arguments;
		ulong global = Image.AddData();
		ulong throwPointer = Image.AddImport(Platform is NativePlatform.Windows ? "_CxxThrowException" : "__cxa_throw");
		ulong systemName = Image.AddText("System");

		foreach (int number in (int[])[Functions.NewObject, Functions.NewArray, Functions.BoxValue, Functions.InitializeClass, Functions.ResolveInternalCall, Functions.CreateException, Functions.SetupClass, Functions.IsAssignableFrom])
		{
			// What they do does not matter, only that they are the end of the line.
			Add(number, c =>
			{
				c.LoadGlobal(rax, global);
				c.add(rax, number);
				c.ret();
			});
		}
		Add(Functions.UnboxObject, c =>
		{
			c.lea(rax, __[first + 16]);
			c.ret();
		});
		Add(Functions.WriteBarrier, c =>
		{
			c.shr(first, 12);
			c.mov(rax, global);
			c.mov(__byte_ptr[rax + first], 1);
			c.ret();
		});
		Add(Functions.StoreReference, c =>
		{
			c.mov(__qword_ptr[first], second);
			c.jmp(AddressOf(Functions.WriteBarrier));
		});
		Add(Functions.Raise, c =>
		{
			c.sub(rsp, 40);
			c.CallThrough(throwPointer);
		});
		AddException(Functions.GetNullReference, "NullReferenceException");
		AddException(Functions.GetIndexOutOfRange, "IndexOutOfRangeException");
		AddException(Functions.GetInvalidCast, "InvalidCastException");
		AddException(Functions.GetArrayTypeMismatch, "ArrayTypeMismatchException");
		Add(Functions.RaiseNullReference, c => WriteThrow(c, Functions.GetNullReference, Functions.Raise));

		void AddException(int number, string name)
		{
			ulong text = Image.AddText(name);
			Add(number, c =>
			{
				c.LoadAddress(third, text);
				c.LoadAddress(second, systemName);
				c.jmp(AddressOf(Functions.CreateException));
			});
		}
	}

	private void AddExports()
	{
		(AssemblerRegister64 first, AssemblerRegister64 second, AssemblerRegister64 third, AssemblerRegister64 _) = Image.Arguments;
		int number = Functions.FirstExport;
		AddExport("il2cpp_object_new", c =>
		{
			c.sub(rsp, 40);
			c.call(AddressOf(Functions.NewObject));
			c.add(rsp, 40);
			c.ret();
		});
		AddExport("il2cpp_array_new_specific", c => c.jmp(AddressOf(Functions.NewArray)));
		AddExport("il2cpp_value_box", c => c.jmp(AddressOf(Functions.BoxValue)));
		AddExport("il2cpp_class_is_assignable_from", c => c.jmp(AddressOf(Functions.IsAssignableFrom)));
		AddExport("il2cpp_object_unbox", c => c.jmp(AddressOf(Functions.UnboxObject)));
		AddExport("il2cpp_runtime_class_init", c => c.jmp(AddressOf(Functions.InitializeClass)));
		AddExport("il2cpp_resolve_icall", c => c.jmp(AddressOf(Functions.ResolveInternalCall)));
		AddExport("il2cpp_raise_exception", c =>
		{
			c.sub(rsp, 40);
			c.xor(second, second);
			c.call(AddressOf(Functions.Raise));
			c.int3();
		});
		AddExport("il2cpp_gc_wbarrier_set_field", c =>
		{
			c.mov(first, second);
			c.mov(second, third);
			c.jmp(AddressOf(Functions.StoreReference));
		});

		AddReader("il2cpp_object_get_class", RuntimeOffset.ObjectClass);
		AddReader("il2cpp_class_get_element_class", RuntimeOffset.ClassElementClass);
		AddExport("il2cpp_class_get_type", c =>
		{
			c.lea(rax, __[first + offsets[RuntimeOffset.ClassType]]);
			c.ret();
		});
		AddReader("il2cpp_class_get_static_field_data", RuntimeOffset.ClassStaticFields);
		AddReader("il2cpp_method_get_class", RuntimeOffset.MethodClass);
		AddShortReader("il2cpp_array_length", RuntimeOffset.ArrayLength);
		AddShortReader("il2cpp_string_length", RuntimeOffset.StringLength);
		AddExport("il2cpp_array_object_header_size", c =>
		{
			c.mov(eax, offsets[RuntimeOffset.ArrayFirstElement]);
			c.ret();
		});
		AddExport("il2cpp_string_chars", c =>
		{
			c.lea(rax, __[first + offsets[RuntimeOffset.StringFirstCharacter]]);
			c.ret();
		});
		AddExport("il2cpp_class_has_parent", c =>
		{
			Label isTooHigh = c.CreateLabel();
			c.push(rbx);
			c.push(r14);
			c.push(rax);
			c.mov(rbx, first);
			c.mov(r14, second);
			c.call(AddressOf(Functions.SetupClass));
			c.movzx(eax, __byte_ptr[r14 + offsets[RuntimeOffset.ClassTypeHierarchyDepth]]);
			c.cmp(__byte_ptr[rbx + offsets[RuntimeOffset.ClassTypeHierarchyDepth]], al);
			c.jb(isTooHigh);
			c.mov(rcx, __[rbx + offsets[RuntimeOffset.ClassTypeHierarchy]]);
			c.cmp(__qword_ptr[rcx + rax * 8 - 8], r14);
			c.sete(al);
			c.add(rsp, 8);
			c.pop(r14);
			c.pop(rbx);
			c.ret();
			c.Label(ref isTooHigh);
			c.xor(eax, eax);
			c.add(rsp, 8);
			c.pop(r14);
			c.pop(rbx);
			c.ret();
		});
		AddExport("il2cpp_object_get_virtual_method", c =>
		{
			Label isClass = c.CreateLabel();
			Label isFound = c.CreateLabel();
			int method = offsets[RuntimeOffset.ClassVirtualTable] + offsets[RuntimeOffset.VirtualEntryMethod];
			c.mov(r10, __[first + offsets[RuntimeOffset.ObjectClass]]);
			c.movzx(eax, __word_ptr[second + offsets[RuntimeOffset.MethodSlot]]);
			c.mov(r11, __[second + offsets[RuntimeOffset.MethodClass]]);
			c.test(__byte_ptr[r11 + 280], 32);
			c.je(isClass);
			c.mov(r9, __[r10 + offsets[RuntimeOffset.ClassInterfaceOffsets]]);
			c.cmp(__[r9], r11);
			c.je(isFound);
			c.xor(eax, eax);
			c.ret();
			c.Label(ref isFound);
			c.add(eax, __dword_ptr[r9 + 8]);
			c.Label(ref isClass);
			c.shl(eax, 4);
			c.add(rax, r10);
			c.mov(rax, __[rax + method]);
			c.ret();
		});

		void AddReader(string name, RuntimeOffset offset)
		{
			AddExport(name, c =>
			{
				c.mov(rax, __[first + offsets[offset]]);
				c.ret();
			});
		}

		void AddShortReader(string name, RuntimeOffset offset)
		{
			AddExport(name, c =>
			{
				c.mov(eax, __dword_ptr[first + offsets[offset]]);
				c.ret();
			});
		}

		void AddExport(string name, Action<Assembler> body)
		{
			Image.AddFunction(number++, body, removedExports.Contains(name) ? null : name);
		}
	}

	private void AddHelpers()
	{
		(AssemblerRegister64 first, AssemblerRegister64 second, AssemblerRegister64 _, AssemblerRegister64 _) = Image.Arguments;
		Add(Functions.InitializeMetadataAndWait, c =>
		{
			c.sub(rsp, 40);
			c.call(AddressOf(Functions.InitializeMetadata));
			c.@lock.or(__dword_ptr[rsp], 0);
			c.add(rsp, 40);
			c.ret();
		});
		Add(Functions.InitializeMetadata, c =>
		{
			Label isReference = c.CreateLabel();
			c.mov(rax, __[first]);
			c.test(al, 1);
			c.jne(isReference);
			c.ret();
			c.Label(ref isReference);
			c.shr(rax, 29);
			c.jmp(__qword_ptr[rax * 8 + 0x1000]);
		});
		Add(Functions.InitializeClassHelper, c => c.jmp(AddressOf(Functions.InitializeClass)));
		Add(Functions.InitializeClassInline, c =>
		{
			c.cmp(__dword_ptr[first + offsets[RuntimeOffset.ClassConstructorFinished]], 0);
			c.je(AddressOf(Functions.InitializeClassHelper));
			c.ret();
		});
		Add(Functions.NewObjectHelper, c => c.jmp(AddressOf(Functions.NewObject)));
		Add(Functions.NewArrayHelper, c =>
		{
			AssemblerRegister32 length = Platform is NativePlatform.Windows ? edx : esi;
			c.mov(length, length);
			c.jmp(AddressOf(Functions.NewArray));
		});
		Add(Functions.BoxHelper, c => c.jmp(AddressOf(Functions.BoxValue)));
		Add(Functions.UnboxHelper, c => c.jmp(AddressOf(Functions.UnboxObject)));
		Add(Functions.IsInstance, c =>
		{
			Label isNothing = c.CreateLabel();
			Label isDone = c.CreateLabel();
			Label isForeign = c.CreateLabel();
			c.push(rbx);
			c.push(rbp);
			c.sub(rsp, 40);
			c.mov(rbx, first);
			c.test(first, first);
			c.je(isNothing);
			c.mov(rbp, __[first + offsets[RuntimeOffset.ObjectClass]]);
			c.mov(first, second);
			c.mov(second, rbp);
			c.call(AddressOf(Functions.IsAssignableFrom));
			c.test(al, al);
			c.jne(isDone);
			c.test(__byte_ptr[rbp + 310], 16);
			c.jne(isForeign);
			c.Label(ref isNothing);
			c.xor(ebx, ebx);
			c.Label(ref isDone);
			c.mov(rax, rbx);
			c.add(rsp, 40);
			c.pop(rbp);
			c.pop(rbx);
			c.ret();
			c.Label(ref isForeign);
			c.mov(first, rbx);
			c.call(AddressOf(Functions.SetupClass));
			c.mov(rbx, rax);
			c.jmp(isDone);
		});
		Add(Functions.CastClass, c =>
		{
			Label isDone = c.CreateLabel();
			Label isObject = c.CreateLabel();
			c.push(rbx);
			c.push(rbp);
			c.sub(rsp, 40);
			c.mov(rbp, second);
			c.mov(rbx, first);
			c.test(first, first);
			c.jne(isObject);
			c.xor(eax, eax);
			c.Label(ref isDone);
			c.add(rsp, 40);
			c.pop(rbp);
			c.pop(rbx);
			c.ret();
			c.Label(ref isObject);
			c.call(AddressOf(Functions.IsInstance));
			c.test(rax, rax);
			c.jne(isDone);
			c.mov(second, rbp);
			c.mov(first, rbx);
			c.call(AddressOf(Functions.ThrowInvalidCast));
			c.int3();
		});
		Add(Functions.WriteBarrierHelper, c => c.jmp(AddressOf(Functions.WriteBarrier)));
		Add(Functions.ThrowNullReference, c =>
		{
			c.sub(rsp, 40);
			c.call(AddressOf(Functions.RaiseNullReference));
			c.int3();
		});
		Add(Functions.CheckNull, c =>
		{
			Label isNull = c.CreateLabel();
			c.test(first, first);
			c.je(isNull);
			c.ret();
			c.Label(ref isNull);
			c.sub(rsp, 40);
			c.call(AddressOf(Functions.ThrowNullReference));
			c.int3();
		});
		Add(Functions.MemoryBarrier, c =>
		{
			c.@lock.or(__dword_ptr[rsp], 0);
			c.ret();
		});
		Add(Functions.ResolveInternalCallHelper, c =>
		{
			Label isMissing = c.CreateLabel();
			c.push(rbx);
			c.mov(rbx, first);
			c.call(AddressOf(Functions.ResolveInternalCall));
			c.test(rax, rax);
			c.je(isMissing);
			c.pop(rbx);
			c.ret();
			c.Label(ref isMissing);
			c.call(AddressOf(Functions.RaiseNullReference));
			c.int3();
		});
		Add(Functions.Throw, c =>
		{
			c.sub(rsp, 40);
			c.mov(__qword_ptr[first + 56], 0);
			c.mov(__qword_ptr[first + 64], 0);
			c.call(AddressOf(Functions.Raise));
			c.int3();
		});
		Add(Functions.ThrowIndexOutOfRange, c => WriteThrow(c, Functions.GetIndexOutOfRange, Functions.Raise));
		Add(Functions.ThrowInvalidCast, c => WriteThrow(c, Functions.GetInvalidCast, Functions.Throw));
		Add(Functions.Unknown, c =>
		{
			c.mov(__qword_ptr[first + 16], second);
			c.ret();
		});
	}

	/// <summary>
	/// Adds methods that call each helper as generated code does, each often enough to count.
	/// </summary>
	private void AddMethods()
	{
		(AssemblerRegister64 first, AssemblerRegister64 second, AssemblerRegister64 _, AssemblerRegister64 _) = Image.Arguments;
		ulong slot = Image.AddSlot(MetadataUsageKind.Class, 1);
		int number = Functions.FirstMethod;
		for (int i = 0; i < 3; i++)
		{
			int entry = offsets[RuntimeOffset.ClassVirtualTable] + i * offsets[RuntimeOffset.VirtualEntrySize];
			AddMethod(c =>
			{
				Label isLoaded = c.CreateLabel();
				Label isInitialized = c.CreateLabel();
				c.sub(rsp, 40);
				c.TestGlobal(slot + 0x100);
				c.jne(isLoaded);
				c.LoadAddress(first, slot);
				c.call(AddressOf(Functions.InitializeMetadataAndWait));
				c.LoadAddress(first, slot);
				c.call(AddressOf(Functions.InitializeMetadata));
				c.Label(ref isLoaded);
				c.LoadGlobal(first, slot);
				c.cmp(__dword_ptr[first + offsets[RuntimeOffset.ClassConstructorFinished]], 0);
				c.jne(isInitialized);
				c.call(AddressOf(Functions.InitializeClassHelper));
				c.Label(ref isInitialized);
				c.LoadGlobal(rax, slot);
				c.mov(rax, __[rax + offsets[RuntimeOffset.ClassStaticFields]]);
				c.mov(eax, __dword_ptr[rax + 8]);
				c.add(rsp, 40);
				c.ret();
			});
			AddMethod(c =>
			{
				c.mov(rax, __[first + offsets[RuntimeOffset.ObjectClass]]);
				c.mov(second, __[rax + entry + offsets[RuntimeOffset.VirtualEntryMethod]]);
				c.jmp(__qword_ptr[rax + entry + offsets[RuntimeOffset.VirtualEntryPointer]]);
			});
		}
		foreach (int helper in (int[])[Functions.InitializeClassInline, Functions.NewObjectHelper, Functions.NewArrayHelper, Functions.BoxHelper, Functions.IsInstance, Functions.CastClass, Functions.IsAssignableFrom, Functions.UnboxHelper])
		{
			AddMethod(c =>
			{
				c.sub(rsp, 40);
				c.LoadGlobal(first, slot);
				c.call(AddressOf(helper));
				c.add(rsp, 40);
				c.ret();
			});
		}
		AddMethod(c =>
		{
			c.mov(__[first + 24], second);
			c.add(first, 24);
			c.jmp(AddressOf(Functions.WriteBarrierHelper));
		});
		AddMethod(c =>
		{
			c.lea(rax, __[first + 32]);
			c.mov(__[rax], second);
			c.mov(first, rax);
			c.jmp(AddressOf(Functions.WriteBarrierHelper));
		});
		foreach (int helper in (int[])[Functions.ThrowNullReference, Functions.CheckNull, Functions.MemoryBarrier, Functions.ResolveInternalCallHelper, Functions.Throw,
			Functions.ThrowIndexOutOfRange, Functions.ThrowInvalidCast, Functions.GetArrayTypeMismatch, Functions.Unknown])
		{
			AddMethod(c =>
			{
				c.sub(rsp, 40);
				c.call(AddressOf(helper));
				c.add(rsp, 40);
				c.ret();
			});
		}

		void AddMethod(Action<Assembler> body)
		{
			Image.AddManaged(number++, body);
		}
	}

	private void Add(int number, Action<Assembler> body)
	{
		Image.AddFunction(number, replacements.GetValueOrDefault(number, body));
	}

	private void WriteThrow(Assembler c, int create, int raise)
	{
		c.sub(rsp, 40);
		c.call(AddressOf(create));
		c.mov(Image.Arguments.First, rax);
		c.xor(Image.Arguments.Second, Image.Arguments.Second);
		c.call(AddressOf(raise));
		c.int3();
	}
}
