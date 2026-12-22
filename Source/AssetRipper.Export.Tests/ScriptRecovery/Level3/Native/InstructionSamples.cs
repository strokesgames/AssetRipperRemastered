using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Every form of every instruction that the semantics know, as short pieces of code that a processor can run.
/// </summary>
/// <remarks>
/// <c>r14</c> points to the memory. A division gets a divisor that cannot fault.
/// </remarks>
internal static class InstructionSamples
{
	private const int MemoryDisplacement = 16;
	private static readonly int[] Widths = [8, 16, 32, 64];
	private static readonly SortedDictionary<string, InstructionSample> All = Create();

	/// <summary>
	/// The names of all samples.
	/// </summary>
	public static IEnumerable<string> Names => All.Keys;

	/// <summary>
	/// The sample with a name.
	/// </summary>
	public static InstructionSample Get(string name)
	{
		return All[name];
	}

	private static SortedDictionary<string, InstructionSample> Create()
	{
		SortedDictionary<string, InstructionSample> samples = new(StringComparer.Ordinal);
		AddBinary(samples);
		AddUnary(samples);
		AddMoves(samples);
		AddStackAccess(samples);
		AddShifts(samples);
		AddProducts(samples);
		AddConditions(samples);
		AddBits(samples);
		AddVectorMoves(samples);
		AddVectorArithmetic(samples);
		AddVectorIntegers(samples);
		AddVectorSelection(samples);
		return samples;
	}

	private static void AddBinary(SortedDictionary<string, InstructionSample> samples)
	{
		foreach (string name in new[] { "Add", "Adc", "Sub", "Sbb", "And", "Or", "Xor", "Cmp" })
		{
			foreach (int width in Widths)
			{
				Register a = GetRegister(0, width);
				Register b = GetRegister(1, width);
				Add(samples, $"{name}_r{width}_rm{width}", a, b);
				Add(samples, $"{name}_r{width}_rm{width}", "memory", c => Instruction.Create(c, a, Memory()));
				Add(samples, $"{name}_rm{width}_r{width}", "memory", c => Instruction.Create(c, Memory(), b));
				Add(samples, $"{name}_rm{width}_imm8", "positive", c => Instruction.Create(c, a, 5));
				Add(samples, $"{name}_rm{width}_imm8", "negative", c => Instruction.Create(c, a, -128));
				Add(samples, $"{name}_rm{width}_imm8", "zero", c => Instruction.Create(c, Memory(), 0));
			}
			Add(samples, $"{name}_rm16_imm16", "smallest", c => Instruction.Create(c, Register.AX, -32768));
			Add(samples, $"{name}_rm32_imm32", "smallest", c => Instruction.Create(c, Register.EAX, int.MinValue));
			Add(samples, $"{name}_rm64_imm32", "smallest", c => Instruction.Create(c, Register.RAX, int.MinValue));
			Add(samples, $"{name}_rm8_r8", "high", c => Instruction.Create(c, Register.AH, Register.DL));
			Add(samples, $"{name}_rm8_r8", "both high", c => Instruction.Create(c, Register.CH, Register.BH));
		}
		foreach (int width in Widths)
		{
			Register a = GetRegister(0, width);
			Add(samples, $"Test_rm{width}_r{width}", a, GetRegister(1, width));
			Add(samples, $"Test_rm{width}_r{width}", "same", c => Instruction.Create(c, a, a));
			Add(samples, $"Test_rm{width}_imm{int.Min(width, 32)}", "memory", c => Instruction.Create(c, Memory(), 0x24));
			Add(samples, $"Xor_rm{width}_r{width}", "same", c => Instruction.Create(c, a, a));
			Add(samples, $"Sub_rm{width}_r{width}", "same", c => Instruction.Create(c, a, a));
			Add(samples, $"Sbb_rm{width}_r{width}", "same", c => Instruction.Create(c, a, a));
		}
	}

	private static void AddUnary(SortedDictionary<string, InstructionSample> samples)
	{
		foreach (string name in new[] { "Inc", "Dec", "Neg", "Not" })
		{
			foreach (int width in Widths)
			{
				Add(samples, $"{name}_rm{width}", "register", c => Instruction.Create(c, GetRegister(0, width)));
				Add(samples, $"{name}_rm{width}", "memory", c => Instruction.Create(c, Memory()));
			}
		}
		Add(samples, "Bswap_r32", "register", c => Instruction.Create(c, Register.EAX));
		Add(samples, "Bswap_r64", "register", c => Instruction.Create(c, Register.RAX));
		foreach (string name in new[] { "Cbw", "Cwde", "Cdqe", "Cwd", "Cdq", "Cqo" })
		{
			Add(samples, name, "accumulator", c => Instruction.Create(c));
		}
		AddCode(samples, "nops", c =>
		{
			c.nop();
			c.nop(5);
			c.endbr64();
			c.prefetchw(__byte_ptr[r14]);
			c.prefetchnta(__byte_ptr[r14]);
		});
	}

	private static void AddMoves(SortedDictionary<string, InstructionSample> samples)
	{
		foreach (int width in Widths)
		{
			Register a = GetRegister(0, width);
			Register b = GetRegister(1, width);
			Add(samples, $"Mov_r{width}_rm{width}", a, b);
			Add(samples, $"Mov_r{width}_rm{width}", "memory", c => Instruction.Create(c, a, Memory()));
			Add(samples, $"Mov_rm{width}_r{width}", "memory", c => Instruction.Create(c, Memory(), a));
			Add(samples, $"Mov_rm{width}_imm{int.Min(width, 32)}", "memory", c => Instruction.Create(c, Memory(), -2));
			Add(samples, $"Xchg_rm{width}_r{width}", a, b);
		}
		AddCode(samples, "mov high bytes", c =>
		{
			c.mov(ah, cl);
			c.mov(dl, bh);
			c.mov(ch, dh);
		});
		AddCode(samples, "mov imm64", c => c.mov(rax, 0x8123456789ABCDEF));
		foreach ((string name, int to, int from) in new[]
		{
			("Movzx_r16_rm8", 16, 8), ("Movzx_r32_rm8", 32, 8), ("Movzx_r64_rm8", 64, 8), ("Movzx_r32_rm16", 32, 16), ("Movzx_r64_rm16", 64, 16),
			("Movsx_r16_rm8", 16, 8), ("Movsx_r32_rm8", 32, 8), ("Movsx_r64_rm8", 64, 8), ("Movsx_r32_rm16", 32, 16), ("Movsx_r64_rm16", 64, 16),
			("Movsxd_r64_rm32", 64, 32),
		})
		{
			Add(samples, name, GetRegister(0, to), GetRegister(1, from));
			Add(samples, name, "memory", c => Instruction.Create(c, GetRegister(0, to), Memory()));
		}
		AddCode(samples, "movzx high byte", c => c.movzx(eax, ch));
		AddCode(samples, "lea", c =>
		{
			c.lea(rax, __[rcx + rdx * 4 + 0x10]);
			c.lea(ebx, __[rcx + rcx * 8 - 7]);
			c.lea(si, __[rdi * 2 + 3]);
			c.lea(r8, __[r9 - 0x12345678]);
		});
		AddCode(samples, "memory in parts", c =>
		{
			c.mov(__byte_ptr[r14 + 3], al);
			c.mov(__word_ptr[r14 + 6], cx);
			c.mov(edx, __dword_ptr[r14 + 2]);
			c.mov(rbx, __qword_ptr[r14 + 1]);
		});
	}

	private static void AddStackAccess(SortedDictionary<string, InstructionSample> samples)
	{
		AddCode(samples, "push and pop", c =>
		{
			c.push(rax);
			c.push(-5);
			c.push(__qword_ptr[r14 + 8]);
			c.pop(rcx);
			c.pop(rdx);
			c.pop(rbx);
		});
		AddCode(samples, "stack slots", c =>
		{
			c.sub(rsp, 0x28);
			c.mov(__qword_ptr[rsp + 8], rax);
			c.mov(__dword_ptr[rsp + 0x10], ecx);
			c.mov(__dword_ptr[rsp + 0x14], edx);
			c.mov(__byte_ptr[rsp + 0xA], bl);
			c.mov(rsi, __qword_ptr[rsp + 8]);
			c.mov(rdi, __qword_ptr[rsp + 0x10]);
			c.mov(r8d, __dword_ptr[rsp + 0xE]);
			c.lea(rsp, __[rsp + 0x28]);
			c.mov(r9d, 1);
			c.test(r9d, r9d);
		});
		AddCode(samples, "leave", c =>
		{
			c.push(rbp);
			c.mov(rbp, rsp);
			c.mov(__qword_ptr[rbp - 8], rax);
			c.sub(rsp, 0x20);
			c.mov(rcx, __qword_ptr[rsp + 0x18]);
			c.leave();
			c.mov(r9d, 1);
			c.test(r9d, r9d);
		});
	}

	private static void AddShifts(SortedDictionary<string, InstructionSample> samples)
	{
		foreach (string name in new[] { "Shl", "Shr", "Sar", "Rol", "Ror" })
		{
			bool losesBits = name is "Shl" or "Shr";
			foreach (int width in Widths)
			{
				Register a = GetRegister(0, width);
				Add(samples, $"{name}_rm{width}_1", "by one", c => Instruction.Create(c, a, 1));
				Add(samples, $"{name}_rm{width}_CL", "register", c => Instruction.Create(c, a, Register.CL), losesBits && width < 32 ? "CO" : "O");
				foreach (int count in new[] { 0, 1, 3, 7, 8, 9, 15, 16, 17, 20, 31, 32, 33, 40, 63, 64, 65 })
				{
					int masked = count & (width == 64 ? 63 : 31);
					string undefined = masked <= 1 ? "" : losesBits && masked >= width ? "CO" : "O";
					Add(samples, $"{name}_rm{width}_imm8", $"by {count}", c => Instruction.Create(c, a, count), undefined);
				}
			}
			Add(samples, $"{name}_rm32_CL", "memory", c => Instruction.Create(c, Memory(), Register.CL), "O");
		}
		foreach (string name in new[] { "Shld", "Shrd" })
		{
			foreach (int width in new[] { 32, 64 })
			{
				Register a = GetRegister(0, width);
				Register filler = GetRegister(2, width);
				Add(samples, $"{name}_rm{width}_r{width}_CL", "register", c => Instruction.Create(c, a, filler, Register.CL), "O");
				foreach (int count in new[] { 0, 1, 5, 31, 32, 63 })
				{
					Add(samples, $"{name}_rm{width}_r{width}_imm8", $"by {count}", c => Instruction.Create(c, a, filler, count), (count & (width - 1)) <= 1 ? "" : "O");
				}
			}
		}
	}

	private static void AddProducts(SortedDictionary<string, InstructionSample> samples)
	{
		const string undefined = "PZS";
		const string everything = "CPZSO";
		foreach (int width in Widths)
		{
			Register a = GetRegister(0, width);
			Register b = GetRegister(1, width);
			Add(samples, $"Imul_rm{width}", "wide", c => Instruction.Create(c, b), undefined);
			Add(samples, $"Mul_rm{width}", "wide", c => Instruction.Create(c, b), undefined);
			Add(samples, $"Mul_rm{width}", "wide memory", c => Instruction.Create(c, Memory()), undefined);
			if (width > 8)
			{
				Add(samples, $"Imul_r{width}_rm{width}", a, b, undefined);
				Add(samples, $"Imul_r{width}_rm{width}", "memory", c => Instruction.Create(c, a, Memory()), undefined);
				Add(samples, $"Imul_r{width}_rm{width}_imm8", "constant", c => Instruction.Create(c, a, b, -100), undefined);
			}
		}
		Add(samples, "Imul_r32_rm32_imm32", "constant", c => Instruction.Create(c, Register.EAX, Register.ECX, 0x12345678), undefined);
		AddCode(samples, "divide signed", c =>
		{
			c.or(ecx, 1);
			c.and(ecx, 0x7FFFFFFF);
			c.cdq();
			c.idiv(ecx);
		}, everything);
		AddCode(samples, "divide signed 64", c =>
		{
			c.mov(rcx, -3L);
			c.cqo();
			c.idiv(rcx);
		}, everything);
		AddCode(samples, "divide signed 16", c =>
		{
			c.mov(cx, 7);
			c.cwd();
			c.idiv(cx);
		}, everything);
		AddCode(samples, "divide unsigned", c =>
		{
			c.or(ecx, 1);
			c.xor(edx, edx);
			c.div(ecx);
		}, everything);
		AddCode(samples, "divide unsigned 64", c =>
		{
			c.or(rcx, 2);
			c.xor(edx, edx);
			c.div(rcx);
		}, everything);
		AddCode(samples, "divide unsigned 8", c =>
		{
			c.or(cl, 1);
			c.movzx(eax, al);
			c.div(cl);
		}, everything);
		AddCode(samples, "remainder by a power of two", c =>
		{
			c.mov(ecx, 8);
			c.xor(edx, edx);
			c.div(ecx);
		}, everything);
	}

	/// <summary>
	/// All 16 conditions after every instruction that sets the flags in its own way.
	/// </summary>
	private static void AddConditions(SortedDictionary<string, InstructionSample> samples)
	{
		foreach (int width in Widths)
		{
			Register a = GetRegister(0, width);
			Register b = GetRegister(1, width);
			foreach (string name in new[] { "Cmp", "Add", "Sub", "And", "Test", "Adc", "Sbb" })
			{
				AddAllConditions(samples, $"conditions after {name} {width}", Instruction.Create(ParseCode($"{name}_rm{width}_r{width}"), a, b));
			}
			foreach (string name in new[] { "Cmp", "Add", "Sub" })
			{
				foreach (int constant in new[] { 1, -1, 0 })
				{
					AddAllConditions(samples, $"conditions after {name} {width} with {constant}", Instruction.Create(ParseCode($"{name}_rm{width}_imm8"), a, constant));
				}
			}
			foreach (string name in new[] { "Inc", "Dec", "Neg" })
			{
				AddAllConditions(samples, $"conditions after {name} {width}", Instruction.Create(ParseCode($"{name}_rm{width}"), a));
			}
			foreach (string name in new[] { "Shl", "Shr", "Sar" })
			{
				AddAllConditions(samples, $"conditions after {name} {width}", Instruction.Create(ParseCode($"{name}_rm{width}_1"), a, 1));
			}
		}
		foreach (string name in new[] { "Ucomiss_xmm_xmmm32", "Comiss_xmm_xmmm32", "Ucomisd_xmm_xmmm64", "Comisd_xmm_xmmm64" })
		{
			AddAllConditions(samples, $"conditions after {name}", Instruction.Create(ParseCode(name), Register.XMM0, Register.XMM1));
			Add(samples, name, "memory", c => Instruction.Create(c, Register.XMM0, Memory()));
		}
		foreach (int width in new[] { 16, 32, 64 })
		{
			foreach (string condition in new[] { "o", "no", "b", "ae", "e", "ne", "be", "a", "s", "ns", "p", "np", "l", "ge", "le", "g" })
			{
				Instruction move = Instruction.Create(ParseCode($"Cmov{condition}_r{width}_rm{width}"), GetRegister(2, width), GetRegister(3, width));
				AddCode(samples, $"cmov{condition} {width}", c =>
				{
					c.cmp(eax, ecx);
					c.AddInstruction(move);
				});
			}
		}
		AddCode(samples, "equal floats", c =>
		{
			c.ucomiss(xmm0, xmm1);
			c.setnp(al);
			c.sete(cl);
			c.and(al, cl);
		});
		AddCode(samples, "carry as a mask", c =>
		{
			c.cmp(eax, ecx);
			c.sbb(eax, eax);
			c.mov(edx, 0);
			c.adc(edx, 0);
		});
	}

	private static void AddAllConditions(SortedDictionary<string, InstructionSample> samples, string name, Instruction instruction)
	{
		AddCode(samples, name, c =>
		{
			c.AddInstruction(instruction);
			for (int i = 0; i < 16; i++)
			{
				// The conditions have consecutive numbers, but every one has three encodings.
				c.db((byte)0x41, (byte)0x0F, (byte)(0x90 + i), (byte)0x46, (byte)i);
			}
		});
	}

	private static void AddBits(SortedDictionary<string, InstructionSample> samples)
	{
		const string undefined = "PSO";
		foreach (string name in new[] { "Bt", "Bts", "Btr", "Btc" })
		{
			foreach (int width in new[] { 16, 32, 64 })
			{
				Add(samples, $"{name}_rm{width}_r{width}", GetRegister(0, width), GetRegister(1, width), undefined);
				Add(samples, $"{name}_rm{width}_imm8", "constant", c => Instruction.Create(c, GetRegister(0, width), 37), undefined);
				Add(samples, $"{name}_rm{width}_imm8", "memory", c => Instruction.Create(c, Memory(), 5), undefined);
			}
		}
	}

	private static void AddVectorMoves(SortedDictionary<string, InstructionSample> samples)
	{
		foreach (string name in new[]
		{
			"Movups_xmm_xmmm128", "Movaps_xmm_xmmm128", "Movupd_xmm_xmmm128", "Movapd_xmm_xmmm128", "Movdqu_xmm_xmmm128", "Movdqa_xmm_xmmm128",
			"Movss_xmm_xmmm32", "Movsd_xmm_xmmm64", "Movq_xmm_xmmm64", "Xorps_xmm_xmmm128", "Xorpd_xmm_xmmm128", "Pxor_xmm_xmmm128",
			"Andps_xmm_xmmm128", "Andpd_xmm_xmmm128", "Pand_xmm_xmmm128", "Orps_xmm_xmmm128", "Orpd_xmm_xmmm128", "Por_xmm_xmmm128",
			"Andnps_xmm_xmmm128", "Andnpd_xmm_xmmm128", "Pandn_xmm_xmmm128",
			"Unpcklps_xmm_xmmm128", "Unpckhps_xmm_xmmm128", "Unpcklpd_xmm_xmmm128", "Unpckhpd_xmm_xmmm128",
			"Punpckldq_xmm_xmmm128", "Punpckhdq_xmm_xmmm128", "Punpcklqdq_xmm_xmmm128", "Punpckhqdq_xmm_xmmm128",
			"Movshdup_xmm_xmmm128", "Movsldup_xmm_xmmm128", "Movddup_xmm_xmmm64",
		})
		{
			Add(samples, name, Register.XMM0, Register.XMM1);
			Add(samples, name, "memory", c => Instruction.Create(c, Register.XMM0, Memory()));
		}
		foreach (string name in new[]
		{
			"Movups_xmmm128_xmm", "Movaps_xmmm128_xmm", "Movdqu_xmmm128_xmm", "Movss_xmmm32_xmm", "Movsd_xmmm64_xmm", "Movq_xmmm64_xmm",
			"Movlps_m64_xmm", "Movlpd_m64_xmm", "Movhps_m64_xmm", "Movhpd_m64_xmm", "Movd_rm32_xmm", "Movq_rm64_xmm",
			"Movntps_m128_xmm", "Movntpd_m128_xmm", "Movntdq_m128_xmm",
		})
		{
			Add(samples, name, "memory", c => Instruction.Create(c, Memory(), Register.XMM0));
		}
		foreach (string name in new[] { "Movlps_xmm_m64", "Movlpd_xmm_m64", "Movhps_xmm_m64", "Movhpd_xmm_m64", "Lddqu_xmm_m128", "Movd_xmm_rm32", "Movq_xmm_rm64" })
		{
			Add(samples, name, "memory", c => Instruction.Create(c, Register.XMM0, Memory()));
		}
		Add(samples, "Movd_xmm_rm32", Register.XMM0, Register.EAX);
		Add(samples, "Movq_xmm_rm64", Register.XMM0, Register.RAX);
		Add(samples, "Movd_rm32_xmm", Register.EAX, Register.XMM0);
		Add(samples, "Movq_rm64_xmm", Register.RAX, Register.XMM0);
		Add(samples, "Movlhps_xmm_xmm", Register.XMM0, Register.XMM1);
		Add(samples, "Movhlps_xmm_xmm", Register.XMM0, Register.XMM1);
		Add(samples, "Xorps_xmm_xmmm128", "same", c => Instruction.Create(c, Register.XMM0, Register.XMM0));
		Add(samples, "Pcmpeqd_xmm_xmmm128", "same", c => Instruction.Create(c, Register.XMM0, Register.XMM0));
		foreach (int order in new[] { 0x00, 0x1B, 0x4E, 0x55, 0xE4, 0xFF, 0xC9 })
		{
			Add(samples, "Shufps_xmm_xmmm128_imm8", $"{order:x}", c => Instruction.Create(c, Register.XMM0, Register.XMM1, order));
			Add(samples, "Shufpd_xmm_xmmm128_imm8", $"{order:x}", c => Instruction.Create(c, Register.XMM0, Register.XMM1, order));
			Add(samples, "Pshufd_xmm_xmmm128_imm8", $"{order:x}", c => Instruction.Create(c, Register.XMM0, Register.XMM1, order));
		}
		foreach (int count in new[] { 0, 4, 8, 15, 16, 20, 255 })
		{
			Add(samples, "Psrldq_xmm_imm8", $"by {count}", c => Instruction.Create(c, Register.XMM0, count));
			Add(samples, "Pslldq_xmm_imm8", $"by {count}", c => Instruction.Create(c, Register.XMM0, count));
		}
	}

	private static void AddVectorArithmetic(SortedDictionary<string, InstructionSample> samples)
	{
		(string Format, string Operand)[] formats = [("ss", "xmmm32"), ("sd", "xmmm64"), ("ps", "xmmm128"), ("pd", "xmmm128")];
		foreach ((string format, string operand) in formats)
		{
			foreach (string name in new[] { "Add", "Sub", "Mul", "Div", "Min", "Max", "Sqrt" })
			{
				AddFloat(samples, $"{name}{format}_xmm_{operand}");
			}
			for (int i = 0; i < 8; i++)
			{
				int predicate = i;
				Add(samples, $"Cmp{format}_xmm_{operand}_imm8", $"predicate {i}", c => Instruction.Create(c, Register.XMM0, Register.XMM1, predicate));
			}
		}
		foreach (string code in new[]
		{
			"Cvtss2sd_xmm_xmmm32", "Cvtsd2ss_xmm_xmmm64", "Cvtps2pd_xmm_xmmm64", "Cvtpd2ps_xmm_xmmm128", "Cvtdq2ps_xmm_xmmm128", "Cvtdq2pd_xmm_xmmm64", "Cvttps2dq_xmm_xmmm128",
			"Cvtps2dq_xmm_xmmm128", "Cvtpd2dq_xmm_xmmm128", "Cvttpd2dq_xmm_xmmm128", "Haddps_xmm_xmmm128", "Haddpd_xmm_xmmm128",
		})
		{
			AddFloat(samples, code);
		}
		foreach ((string format, string operand) in formats)
		{
			for (int i = 0; i < 16; i++)
			{
				int control = i;
				Add(samples, $"Round{format}_xmm_{operand}_imm8", $"control {i}", c => Instruction.Create(c, Register.XMM0, Register.XMM1, control), "", true);
			}
			Add(samples, $"Round{format}_xmm_{operand}_imm8", "memory", c => Instruction.Create(c, Register.XMM0, Memory(), 9), "", true);
		}
		foreach (int width in new[] { 32, 64 })
		{
			foreach ((string format, string operand) in formats[..2])
			{
				Register integer = GetRegister(0, width);
				Add(samples, $"Cvtsi2{format}_xmm_rm{width}", Register.XMM0, integer);
				Add(samples, $"Cvtsi2{format}_xmm_rm{width}", "memory", c => Instruction.Create(c, Register.XMM0, Memory()));
				Add(samples, $"Cvtt{format}2si_r{width}_{operand}", integer, Register.XMM0);
				Add(samples, $"Cvtt{format}2si_r{width}_{operand}", "memory", c => Instruction.Create(c, integer, Memory()));
				Add(samples, $"Cvt{format}2si_r{width}_{operand}", integer, Register.XMM0);
				Add(samples, $"Cvt{format}2si_r{width}_{operand}", "memory", c => Instruction.Create(c, integer, Memory()));
			}
		}
	}

	/// <summary>
	/// The operations on the integers in the lanes of a register.
	/// </summary>
	private static void AddVectorIntegers(SortedDictionary<string, InstructionSample> samples)
	{
		foreach (string name in new[]
		{
			"Paddb", "Paddw", "Paddd", "Paddq", "Psubb", "Psubw", "Psubd", "Psubq", "Pmullw", "Pmulld", "Pmulhw", "Pmulhuw", "Pmuludq", "Pmuldq",
			"Pcmpeqb", "Pcmpeqw", "Pcmpeqd", "Pcmpeqq", "Pcmpgtb", "Pcmpgtw", "Pcmpgtd", "Pcmpgtq",
			"Pminsb", "Pminsw", "Pminsd", "Pminub", "Pminuw", "Pminud", "Pmaxsb", "Pmaxsw", "Pmaxsd", "Pmaxub", "Pmaxuw", "Pmaxud",
			"Packsswb", "Packssdw", "Packuswb", "Packusdw", "Punpcklbw", "Punpckhbw", "Punpcklwd", "Punpckhwd",
		})
		{
			Add(samples, $"{name}_xmm_xmmm128", Register.XMM0, Register.XMM1);
			Add(samples, $"{name}_xmm_xmmm128", "memory", c => Instruction.Create(c, Register.XMM0, Memory()));
		}
		foreach ((string name, int width) in new[] { ("Psllw", 16), ("Pslld", 32), ("Psllq", 64), ("Psrlw", 16), ("Psrld", 32), ("Psrlq", 64), ("Psraw", 16), ("Psrad", 32) })
		{
			foreach (int count in new[] { 0, 1, width / 2, width - 1, width, 255 })
			{
				Add(samples, $"{name}_xmm_imm8", $"by {count}", c => Instruction.Create(c, Register.XMM0, count));
			}
			Add(samples, $"{name}_xmm_xmmm128", Register.XMM0, Register.XMM1);
			AddCode(samples, $"{name} by a small count", c =>
			{
				c.and(eax, width - 1);
				c.movd(xmm1, eax);
				c.AddInstruction(Instruction.Create(ParseCode($"{name}_xmm_xmmm128"), Register.XMM0, Register.XMM1));
			});
		}
		foreach (string sign in new[] { "zx", "sx" })
		{
			foreach ((string lanes, int size) in new[] { ("bw", 64), ("bd", 32), ("bq", 16), ("wd", 64), ("wq", 32), ("dq", 64) })
			{
				Add(samples, $"Pmov{sign}{lanes}_xmm_xmmm{size}", Register.XMM0, Register.XMM1);
				Add(samples, $"Pmov{sign}{lanes}_xmm_xmmm{size}", "memory", c => Instruction.Create(c, Register.XMM0, Memory()));
			}
		}
	}

	/// <summary>
	/// Everything that moves or chooses single lanes.
	/// </summary>
	private static void AddVectorSelection(SortedDictionary<string, InstructionSample> samples)
	{
		foreach (int i in new[] { 0, 1, 2, 3, 7, 13, 0x1D, 0x4A, 0x90, 0xF0, 0xFF })
		{
			Add(samples, "Insertps_xmm_xmmm32_imm8", $"{i:x}", c => Instruction.Create(c, Register.XMM0, Register.XMM1, i));
			Add(samples, "Insertps_xmm_xmmm32_imm8", $"{i:x} memory", c => Instruction.Create(c, Register.XMM0, Memory(), i));
			Add(samples, "Extractps_rm32_xmm_imm8", $"{i:x}", c => Instruction.Create(c, Register.EAX, Register.XMM0, i));
			Add(samples, "Extractps_rm32_xmm_imm8", $"{i:x} memory", c => Instruction.Create(c, Memory(), Register.XMM0, i));
			Add(samples, "Pinsrb_xmm_r32m8_imm8", $"{i:x}", c => Instruction.Create(c, Register.XMM0, Register.EAX, i));
			Add(samples, "Pinsrb_xmm_r32m8_imm8", $"{i:x} memory", c => Instruction.Create(c, Register.XMM0, Memory(), i));
			Add(samples, "Pinsrw_xmm_r32m16_imm8", $"{i:x}", c => Instruction.Create(c, Register.XMM0, Register.EAX, i));
			Add(samples, "Pinsrw_xmm_r32m16_imm8", $"{i:x} memory", c => Instruction.Create(c, Register.XMM0, Memory(), i));
			Add(samples, "Pinsrd_xmm_rm32_imm8", $"{i:x}", c => Instruction.Create(c, Register.XMM0, Register.EAX, i));
			Add(samples, "Pinsrq_xmm_rm64_imm8", $"{i:x}", c => Instruction.Create(c, Register.XMM0, Register.RAX, i));
			Add(samples, "Pextrb_r32m8_xmm_imm8", $"{i:x}", c => Instruction.Create(c, Register.EAX, Register.XMM0, i));
			Add(samples, "Pextrb_r32m8_xmm_imm8", $"{i:x} memory", c => Instruction.Create(c, Memory(), Register.XMM0, i));
			Add(samples, "Pextrw_r32_xmm_imm8", $"{i:x}", c => Instruction.Create(c, Register.EAX, Register.XMM0, i));
			Add(samples, "Pextrw_r32m16_xmm_imm8", $"{i:x} memory", c => Instruction.Create(c, Memory(), Register.XMM0, i));
			Add(samples, "Pextrd_rm32_xmm_imm8", $"{i:x}", c => Instruction.Create(c, Register.EAX, Register.XMM0, i));
			Add(samples, "Pextrq_rm64_xmm_imm8", $"{i:x}", c => Instruction.Create(c, Register.RAX, Register.XMM0, i));
			foreach (string name in new[] { "Pblendw", "Blendps", "Blendpd", "Pshuflw", "Pshufhw", "Palignr" })
			{
				Add(samples, $"{name}_xmm_xmmm128_imm8", $"{i:x}", c => Instruction.Create(c, Register.XMM0, Register.XMM1, i));
			}
		}
		foreach (string name in new[] { "Pblendvb", "Blendvps", "Blendvpd" })
		{
			Add(samples, $"{name}_xmm_xmmm128", Register.XMM1, Register.XMM2);
			Add(samples, $"{name}_xmm_xmmm128", "memory", c => Instruction.Create(c, Register.XMM1, Memory()));
		}
		foreach (string name in new[] { "Pmovmskb", "Movmskps", "Movmskpd" })
		{
			Add(samples, $"{name}_r32_xmm", Register.EAX, Register.XMM0);
		}
		AddCode(samples, "bytes in a constant order", c =>
		{
			c.mov(rax, 0x0F00_80FF_0302_0100);
			c.mov(rcx, 0x0706_0504_9A0B_0C1D);
			c.movq(xmm1, rax);
			c.movq(xmm2, rcx);
			c.punpcklqdq(xmm1, xmm2);
			c.pshufb(xmm0, xmm1);
		});
		Add(samples, "Ptest_xmm_xmmm128", Register.XMM0, Register.XMM1);
		AddCode(samples, "test bits of vectors", c =>
		{
			c.pand(xmm0, xmm1);
			c.ptest(xmm0, xmm1);
			c.ptest(xmm2, xmm2);
			c.sete(al);
			c.ptest(xmm1, xmm0);
		});
	}

	private static MemoryOperand Memory()
	{
		return new MemoryOperand(Register.R14, MemoryDisplacement);
	}

	/// <summary>
	/// The part of a register with some width. The registers are <c>rax</c>, <c>rcx</c>, <c>rdx</c> and <c>rbx</c>.
	/// </summary>
	private static Register GetRegister(int index, int width)
	{
		Register first = width switch
		{
			8 => Register.AL,
			16 => Register.AX,
			32 => Register.EAX,
			_ => Register.RAX,
		};
		return first + index;
	}

	private static Code ParseCode(string name)
	{
		return Enum.Parse<Code>(name);
	}

	private static void Add(SortedDictionary<string, InstructionSample> samples, string code, Register a, Register b, string undefinedFlags = "")
	{
		Add(samples, code, "registers", c => Instruction.Create(c, a, b), undefinedFlags);
	}

	private static void Add(SortedDictionary<string, InstructionSample> samples, string code, string variant, Func<Code, Instruction> create, string undefinedFlags = "", bool isFloat = false)
	{
		Instruction instruction = create(ParseCode(code));
		samples.Add($"{code} {variant}", new InstructionSample(c => c.AddInstruction(instruction), undefinedFlags, isFloat));
	}

	private static void AddFloat(SortedDictionary<string, InstructionSample> samples, string code)
	{
		Add(samples, code, "registers", c => Instruction.Create(c, Register.XMM0, Register.XMM1), "", true);
		Add(samples, code, "memory", c => Instruction.Create(c, Register.XMM0, Memory()), "", true);
	}

	private static void AddCode(SortedDictionary<string, InstructionSample> samples, string name, Action<Assembler> assemble, string undefinedFlags = "")
	{
		samples.Add(name, new InstructionSample(assemble, undefinedFlags, false));
	}
}
