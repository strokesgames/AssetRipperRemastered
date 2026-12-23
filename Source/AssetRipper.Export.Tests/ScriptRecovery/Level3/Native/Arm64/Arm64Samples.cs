using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using System.Globalization;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// One instruction of each form that generated code and the runtime have in builds with four versions of Unity.
/// </summary>
internal static class Arm64Samples
{
	/// <summary>
	/// The address where it matters, the word, and the text that LLVM's disassembler writes with <c>-M no-aliases</c>, with decimal numbers.
	/// </summary>
	public const string Text = """
		0 9a000040 adc x0, x2, x0
		0 914043ff add sp, sp, #16, lsl #12
		0 910183ff add sp, sp, #96
		0 8b2463ff add sp, sp, x4
		0 910002ff add sp, x23, #0
		0 0e688400 add v0.4h, v0.4h, v8.4h
		0 0e268400 add v0.8b, v0.8b, v6.8b
		0 4ee28463 add v3.2d, v3.2d, v2.2d
		0 0ea184a5 add v5.2s, v5.2s, v1.2s
		0 0b37a2c1 add w1, w22, w23, sxth
		0 1100054a add w10, w10, #1
		0 0b390118 add w24, w8, w25, uxtb
		0 0b1606c8 add w8, w22, w22, lsl #1
		0 11522508 add w8, w8, #1161, lsl #12
		0 0b338108 add w8, w8, w19, sxtb
		0 0b480d28 add w8, w9, w8, lsr #3
		0 0b8a1529 add w9, w9, w10, asr #5
		0 0b222129 add w9, w9, w2, uxth
		0 0b140129 add w9, w9, w20
		0 91074000 add x0, x0, #464
		0 8b208820 add x0, x1, w0, sxtb #2
		0 8b20a360 add x0, x27, w0, sxth
		0 910043e1 add x1, sp, #16
		0 8b21a861 add x1, x3, w1, sxth #2
		0 8b8a12ab add x11, x21, x10, asr #4
		0 8b3c010b add x11, x8, w28, uxtb
		0 8b080008 add x8, x0, x8
		0 8b28c028 add x8, x1, w8, sxtw
		0 8b294148 add x8, x10, w9, uxtw
		0 8b212108 add x8, x8, w1, uxth
		0 8b29d108 add x8, x8, w9, sxtw #4
		0 8b284d28 add x8, x9, w8, uxtw #3
		0 8b48fd28 add x8, x9, x8, lsr #63
		0 914023e9 add x9, sp, #8, lsl #12
		0 8b2b0809 add x9, x0, w11, uxtb #2
		0 8b353109 add x9, x8, w21, uxth #4
		0 91400529 add x9, x9, #1, lsl #12
		0 8b081129 add x9, x9, x8, lsl #4
		0 5ef1b800 addp d0, v0.2d
		0 2b897d00 adds w0, w8, w9, asr #31
		0 2b020d2a adds w10, w9, w2, lsl #3
		0 310005ce adds w14, w14, #1
		0 2b1b03bd adds w29, w29, w27
		0 2b28217f adds wzr, w11, w8, uxth
		0 3140211f adds wzr, w8, #8, lsl #12
		0 ab214000 adds x0, x0, w1, uxtw
		0 b1027900 adds x0, x8, #158
		0 ab4b8100 adds x0, x8, x11, lsr #32
		0 ab28c920 adds x0, x9, w8, sxtw #2
		0 ab3446b4 adds x20, x21, w20, uxtw #1
		0 ab29c108 adds x8, x8, w9, sxtw
		0 ab140108 adds x8, x8, x20
		0 ab0d8129 adds x9, x9, x13, lsl #32
		0 4eb1b800 addv s0, v0.4s
		1000 10ffff00 adr x0, 4064
		12ee414 b000ed00 adrp x0, 50917376
		0 0e211c00 and v0.8b, v0.8b, v1.8b
		0 12000000 and w0, w0, #1
		0 0a1c06ea and w10, w23, w28, lsl #1
		0 0acf084c and w12, w2, w15, ror #2
		0 0a540d18 and w24, w8, w20, lsr #3
		0 0a0a0108 and w8, w8, w10
		0 0a897d08 and w8, w8, w9, asr #31
		0 92401c21 and x1, x1, #255
		0 8a0a012a and x10, x9, x10
		0 8a4f21ce and x14, x14, x15, lsr #8
		0 8a968109 and x9, x8, x22, asr #32
		0 7200010c ands w12, w8, #1
		0 6a080295 ands w21, w20, w8
		0 6a491108 ands w8, w8, w9, lsr #4
		0 ea95810a ands x10, x8, x21, asr #32
		0 f274cd14 ands x20, x8, #18446744073709547520
		0 ea090108 ands x8, x8, x9
		0 13057d2a asr w10, w9, #5
		0 1ad92b09 asr w9, w24, w25
		0 937ffc28 asr x8, x1, #63
		0 9ac92949 asr x9, x10, x9
		12ee41c 14766a45 b 50892080
		12ee690 54000100 b.eq 19850928
		0 331f7829 bfi w9, w1, #1, #31
		0 b37ff96c bfi x12, x11, #1, #63
		0 33000028 bfxil w8, w1, #0, #1
		0 b3403ea1 bfxil x1, x21, #0, #16
		0 2f07b7e0 bic v0.4h, #255, lsl #8
		0 0e611c00 bic v0.8b, v0.8b, v1.8b
		0 2f047401 bic v1.2s, #128, lsl #24
		0 0af554f8 bic w24, w7, w21, ror #21
		0 0a2002c9 bic w9, w22, w0
		0 0a601ee9 bic w9, w23, w0, lsr #7
		0 0aa97d29 bic w9, w9, w9, asr #31
		0 8a210231 bic x17, x17, x1
		0 8aa0fc09 bic x9, x0, x0, asr #63
		0 6a290115 bics w21, w8, w9
		0 6a787d1f bics wzr, w8, w24, lsr #31
		0 ea28013f bics xzr, x9, x8
		0 2ee61ce4 bif v4.8b, v7.8b, v6.8b
		0 6ea11c40 bit v0.16b, v2.16b, v1.16b
		12ee48c 94073ae9 bl 21745712
		0 d63f0120 blr x9
		0 d61f0200 br x16
		0 d4200020 brk #1
		0 2e601ce3 bsl v3.8b, v7.8b, v0.8b
		12f0788 350000e8 cbnz w8, 19859364
		12ee7c0 b5000060 cbnz x0, 19851212
		12ef848 340001c8 cbz w8, 19855488
		12ee434 b4000060 cbz x0, 19850304
		0 3a450840 ccmn w2, #5, #0, eq
		0 7a490140 ccmp w10, w9, #0, eq
		0 7a400b40 ccmp w26, #0, #0, eq
		0 fa400900 ccmp x8, #0, #0, eq
		0 fa420120 ccmp x9, x2, #0, eq
		0 5ac01129 clz w9, w9
		0 dac01308 clz x8, x24
		0 6ee28c00 cmeq v0.2d, v0.2d, v2.2d
		0 2ea18c00 cmeq v0.2s, v0.2s, v1.2s
		0 4ea09821 cmeq v1.4s, v1.4s, #0
		0 6e238c42 cmeq v2.16b, v2.16b, v3.16b
		0 4ee09842 cmeq v2.2d, v2.2d, #0
		0 2e658c84 cmeq v4.4h, v4.4h, v5.4h
		0 0ea03441 cmgt v1.2s, v2.2s, v0.2s
		0 4e213443 cmgt v3.16b, v2.16b, v1.16b
		0 2e603520 cmhi v0.4h, v9.4h, v0.4h
		0 2ea23421 cmhi v1.2s, v1.2s, v2.2s
		0 2e2134a1 cmhi v1.8b, v5.8b, v1.8b
		0 6ee53426 cmhi v6.2d, v1.2d, v5.2d
		0 2ea23c22 cmhs v2.2s, v1.2s, v2.2s
		0 6ee33c04 cmhs v4.2d, v0.2d, v3.2d
		0 0e60a800 cmlt v0.4h, v0.4h, #0
		0 0ea0a842 cmlt v2.2s, v2.2s, #0
		0 4e20a823 cmlt v3.16b, v1.16b, #0
		0 4ea08c00 cmtst v0.4s, v0.4s, v0.4s
		0 1a880140 csel w0, w10, w8, eq
		0 9a880128 csel x8, x9, x8, eq
		0 1a880508 csinc w8, w8, w8, eq
		0 9a890700 csinc x0, x24, x9, eq
		0 5a880108 csinv w8, w8, w8, eq
		0 da880113 csinv x19, x8, x8, eq
		0 5a880508 csneg w8, w8, w8, eq
		0 da890521 csneg x1, x9, x9, eq
		0 d5033bbf dmb ish
		0 d50339bf dmb ishld
		0 4e020c20 dup v0.8h, w1
		0 4e010c61 dup v1.16b, w3
		0 4e180401 dup v1.2d, v0.d[1]
		0 4e080d01 dup v1.2d, x8
		0 0e040401 dup v1.2s, v0.s[0]
		0 0e040d03 dup v3.2s, w8
		0 4a200028 eon w8, w1, w0
		0 2e211c00 eor v0.8b, v0.8b, v1.8b
		0 4a140000 eor w0, w0, w20
		0 4a400500 eor w0, w8, w0, lsr #1
		0 4a082100 eor w0, w8, w8, lsl #8
		0 5200012c eor w12, w9, #1
		0 4ac77def eor w15, w15, w7, ror #31
		0 4a960908 eor w8, w8, w22, asr #2
		0 ca82fc41 eor x1, x2, x2, asr #63
		0 ca49050d eor x13, x8, x9, lsr #1
		0 d24016c8 eor x8, x22, #63
		0 cad34908 eor x8, x8, x19, ror #18
		0 ca020108 eor x8, x8, x2
		0 6e004001 ext v1.16b, v0.16b, v0.16b, #8
		0 13826c48 extr w8, w2, w2, #27
		0 93d33a68 extr x8, x19, x19, #14
		0 7ee0d500 fabd d0, d8, d0
		0 7eacd402 fabd s2, s0, s12
		0 1e60c120 fabs d0, d9
		0 1e20c181 fabs s1, s12
		0 0ea0f800 fabs v0.2s, v0.2s
		0 1e612801 fadd d1, d0, d1
		0 1e212921 fadd s1, s9, s1
		0 4e60d420 fadd v0.2d, v1.2d, v0.2d
		0 0e21d400 fadd v0.2s, v0.2s, v1.2s
		0 7e30d800 faddp s0, v0.2s
		0 1e63a482 fccmp d4, d3, #2, ge
		0 1e200420 fccmp s1, s0, #0, eq
		0 4e20e420 fcmeq v0.4s, v1.4s, v0.4s
		0 4e61e401 fcmeq v1.2d, v0.2d, v1.2d
		0 0ea0d822 fcmeq v2.2s, v1.2s, #0.0
		0 2e20e420 fcmge v0.2s, v1.2s, v0.2s
		0 2ea7e403 fcmgt v3.2s, v0.2s, v7.2s
		0 0ea0c864 fcmgt v4.2s, v3.2s, #0.0
		0 0ea0e801 fcmlt v1.2s, v0.2s, #0.0
		0 1e612000 fcmp d0, d1
		0 1e602108 fcmp d8, #0.0
		0 1e202008 fcmp s0, #0.0
		0 1e212100 fcmp s8, s1
		0 1e610c00 fcsel d0, d0, d1, eq
		0 1e200c2b fcsel s11, s1, s0, eq
		0 1e22c100 fcvt d0, s8
		0 1e624000 fcvt s0, d0
		0 0e617800 fcvtl v0.2d, v0.2s
		0 1e30010a fcvtms w10, s8
		0 1e700008 fcvtms w8, d0
		0 9e700169 fcvtms x9, d11
		0 1e28010a fcvtps w10, s8
		0 1e680008 fcvtps w8, d0
		0 9e280009 fcvtps x9, s0
		0 1e690015 fcvtpu w21, d0
		0 9e690016 fcvtpu x22, d0
		0 5ea1b900 fcvtzs s0, s8
		0 4ee1b800 fcvtzs v0.2d, v0.2d
		0 0ea1b842 fcvtzs v2.2s, v2.2s
		0 1e780028 fcvtzs w8, d1
		0 1e380009 fcvtzs w9, s0
		0 1e18e809 fcvtzs w9, s0, #6
		0 9e780009 fcvtzs x9, d0
		0 9e380009 fcvtzs x9, s0
		0 1e790049 fcvtzu w9, d2
		0 1e390009 fcvtzu w9, s0
		0 9e39002d fcvtzu x13, s1
		0 9e790015 fcvtzu x21, d0
		0 1e611863 fdiv d3, d3, d1
		0 1e201842 fdiv s2, s2, s0
		0 2e21fc61 fdiv v1.2s, v3.2s, v1.2s
		0 1f49002a fmadd d10, d1, d9, d0
		0 1e624801 fmax d1, d0, d2
		0 1e224800 fmax s0, s0, s2
		0 1e616800 fmaxnm d0, d0, d1
		0 1e206821 fmaxnm s1, s1, s0
		0 1e6c5902 fmin d2, d8, d12
		0 1e245864 fmin s4, s3, s4
		0 1e217800 fminnm s0, s0, s1
		0 1e7c1001 fmov d1, #-0.50000000
		0 9e670101 fmov d1, x8
		0 1e604008 fmov d8, d0
		0 1e270101 fmov s1, w8
		0 1e2e1002 fmov s2, #1.00000000
		0 1e204068 fmov s8, s3
		0 6f07f600 fmov v0.2d, #-1.00000000
		0 0f03f600 fmov v0.2s, #1.00000000
		0 1e260028 fmov w8, s1
		0 9e660028 fmov x8, d1
		0 1f49a961 fmsub d1, d11, d9, d10
		0 1e610800 fmul d0, d0, d1
		0 1e210821 fmul s1, s1, s1
		0 5fb49051 fmul s17, s2, v20.s[1]
		0 2e20dc00 fmul v0.2s, v0.2s, v0.2s
		0 0f809021 fmul v1.2s, v1.2s, v0.s[0]
		0 1e614001 fneg d1, d0
		0 1e214063 fneg s3, s3
		0 6ee0f880 fneg v0.2d, v4.2d
		0 2ea0f96b fneg v11.2s, v11.2s
		0 1f6a8401 fnmsub d1, d0, d10, d1
		0 1e618841 fnmul d1, d2, d1
		0 1e208900 fnmul s0, s8, s0
		0 1e654000 frintm d0, d0
		0 1e254021 frintm s1, s1
		0 0e219863 frintm v3.2s, v3.2s
		0 1e64c000 frintp d0, d0
		0 1e24c00b frintp s11, s0
		0 1e61c000 fsqrt d0, d0
		0 1e21c002 fsqrt s2, s0
		0 1e613801 fsub d1, d0, d1
		0 1e293948 fsub s8, s10, s9
		0 0ea0d400 fsub v0.2s, v0.2s, v0.2s
		0 d503245f hint #34
		0 6e180420 ins v0.d[1], v1.d[0]
		0 4e181d00 ins v0.d[1], x8
		0 4e061d40 ins v0.h[1], w10
		0 4e031d41 ins v1.b[1], w10
		0 4e0c1d21 ins v1.s[1], w9
		0 6e050402 ins v2.b[2], v0.b[0]
		0 6e1604c2 ins v2.h[5], v6.h[0]
		0 6e0c0483 ins v3.s[1], v4.s[0]
		0 88dffd15 ldar w21, [x8]
		0 c8dffd01 ldar x1, [x8]
		0 08dffd08 ldarb w8, [x8]
		0 885ffc40 ldaxr w0, [x2]
		0 c85ffe93 ldaxr x19, [x20]
		0 085ffc20 ldaxrb w0, [x1]
		0 6d420400 ldp d0, d1, [x0, #32]
		0 6cc42beb ldp d11, d10, [sp], #64
		0 6dc226e8 ldp d8, d9, [x23, #32]!
		0 6d4123e9 ldp d9, d8, [sp, #16]
		0 ad4007e0 ldp q0, q1, [sp, #0]
		0 acc103e1 ldp q1, q0, [sp], #32
		0 adff0001 ldp q1, q0, [x0, #-32]!
		0 ad404430 ldp q16, q17, [x1, #0]
		0 acc111a3 ldp q3, q4, [x13], #32
		0 2d4007e0 ldp s0, s1, [sp, #0]
		0 2d420400 ldp s0, s1, [x0, #16]
		0 2dc40760 ldp s0, s1, [x27, #32]!
		0 294327ea ldp w10, w9, [sp, #24]
		0 29462408 ldp w8, w9, [x0, #48]
		0 29c12d49 ldp w9, w11, [x10, #8]!
		0 a953a122 ldp x2, x8, [x9, #312]
		0 a9414ff4 ldp x20, x19, [sp, #16]
		0 a9cbd2b6 ldp x22, x20, [x21, #184]!
		0 a8c10403 ldp x3, x1, [x0], #16
		0 a8c257fe ldp x30, x21, [sp], #32
		0 694523ea ldpsw x10, x8, [sp, #40]
		0 69402809 ldpsw x9, x10, [x0, #0]
		0 3d45d7e0 ldr b0, [sp, #373]
		0 3c746ae0 ldr b0, [x23, x20, lsl #0]
		0 3d400100 ldr b0, [x8, #0]
		0 fd4007e0 ldr d0, [sp, #8]
		0 fc408400 ldr d0, [x0], #8
		0 fd400a60 ldr d0, [x19, #16]
		0 fc686aa0 ldr d0, [x21, x8, lsl #0]
		0 fc420f60 ldr d0, [x27, #32]!
		0 fc62d900 ldr d0, [x8, w2, sxtw #3]
		0 fc4207ea ldr d10, [sp], #32
		0 fc6c5ac2 ldr d2, [x22, w12, uxtw #3]
		0 7d400000 ldr h0, [x0, #0]
		0 3dc003e0 ldr q0, [sp, #0]
		0 3cc207e0 ldr q0, [sp], #32
		0 3cc10400 ldr q0, [x0], #16
		0 3ce96960 ldr q0, [x11, x9, lsl #0]
		0 3cf5dac0 ldr q0, [x22, w21, sxtw #4]
		0 3cc10d00 ldr q0, [x8, #16]!
		0 3dc00832 ldr q18, [x1, #32]
		0 bd400400 ldr s0, [x0, #4]
		0 bc745aa0 ldr s0, [x21, w20, uxtw #2]
		0 bc686aa0 ldr s0, [x21, x8, lsl #0]
		0 bc75dac0 ldr s0, [x22, w21, sxtw #2]
		0 bc404500 ldr s0, [x8], #4
		0 bd4063f0 ldr s16, [sp, #96]
		0 bc420ee8 ldr s8, [x23, #32]!
		0 b9400fe0 ldr w0, [sp, #12]
		0 b8686800 ldr w0, [x0, x8, lsl #0]
		0 b86c590b ldr w11, [x8, w12, uxtw #2]
		0 b840450b ldr w11, [x8], #4
		0 b87bcaba ldr w26, [x21, w27, sxtw]
		0 b9401a68 ldr w8, [x19, #24]
		0 b875dac8 ldr w8, [x22, w21, sxtw #2]
		0 b8410c09 ldr w9, [x0, #16]!
		0 f861d800 ldr x0, [x0, w1, sxtw #3]
		0 f86b680c ldr x12, [x0, x11, lsl #0]
		0 f8755ad4 ldr x20, [x22, w21, uxtw #3]
		0 f9402bfe ldr x30, [sp, #80]
		0 f84207fe ldr x30, [sp], #32
		0 f9400008 ldr x8, [x0, #0]
		0 f84086a8 ldr x8, [x21], #8
		0 f8428ee8 ldr x8, [x23, #40]!
		0 394073e0 ldrb w0, [sp, #28]
		0 3840ae8a ldrb w10, [x20, #10]!
		0 3840150b ldrb w11, [x8], #1
		0 3868692b ldrb w11, [x9, x8, lsl #0]
		0 39406268 ldrb w8, [x19, #24]
		0 3875cac8 ldrb w8, [x22, w21, sxtw]
		0 38614909 ldrb w9, [x8, w1, uxtw]
		0 79401be0 ldrh w0, [sp, #12]
		0 78746900 ldrh w0, [x8, x20, lsl #0]
		0 78775aa1 ldrh w1, [x21, w23, uxtw #1]
		0 78684a95 ldrh w21, [x20, w8, uxtw]
		0 7868c948 ldrh w8, [x10, w8, sxtw]
		0 7940a048 ldrh w8, [x2, #80]
		0 78408e88 ldrh w8, [x20, #8]!
		0 78402688 ldrh w8, [x20], #2
		0 7875dac8 ldrh w8, [x22, w21, sxtw #1]
		0 39c033e1 ldrsb w1, [sp, #12]
		0 38ea6baa ldrsb w10, [x29, x10, lsl #0]
		0 38c0154b ldrsb w11, [x10], #1
		0 39c04008 ldrsb w8, [x0, #16]
		0 38e84ba8 ldrsb w8, [x29, w8, uxtw]
		0 39800020 ldrsb x0, [x1, #0]
		0 78e0da80 ldrsh w0, [x20, w0, sxtw #1]
		0 78f36aa0 ldrsh w0, [x21, x19, lsl #0]
		0 78c0852b ldrsh w11, [x9], #8
		0 79c03002 ldrsh w2, [x0, #24]
		0 79c043e8 ldrsh w8, [sp, #32]
		0 79800020 ldrsh x0, [x1, #0]
		0 78802568 ldrsh x8, [x11], #2
		0 b8a97b6a ldrsw x10, [x27, x9, lsl #2]
		0 b8818d0b ldrsw x11, [x8, #24]!
		0 b880450c ldrsw x12, [x8], #4
		0 b8a9d96d ldrsw x13, [x11, w9, sxtw #2]
		0 b9806be2 ldrsw x2, [sp, #104]
		0 b8a8cab6 ldrsw x22, [x21, w8, sxtw]
		0 b8a85928 ldrsw x8, [x9, w8, uxtw #2]
		0 b9800149 ldrsw x9, [x10, #0]
		0 fc4103e0 ldur d0, [sp, #16]
		0 fc414000 ldur d0, [x0, #20]
		0 3cc083e0 ldur q0, [sp, #8]
		0 3cc04000 ldur q0, [x0, #4]
		0 bc5fc3a0 ldur s0, [x29, #-4]
		0 b8406008 ldur w8, [x0, #6]
		0 b84363e9 ldur w9, [sp, #54]
		0 f84043e0 ldur x0, [sp, #4]
		0 f85f814b ldur x11, [x10, #-8]
		0 385e03a8 ldurb w8, [x29, #-32]
		0 784193ea ldurh w10, [sp, #25]
		0 785fe18d ldurh w13, [x12, #-2]
		0 38d9c3a8 ldursb w8, [x29, #-100]
		0 3899c3a8 ldursb x8, [x29, #-100]
		0 78c01080 ldursh w0, [x4, #1]
		0 78801148 ldursh x8, [x10, #1]
		0 b89fc329 ldursw x9, [x25, #-4]
		0 885f7c40 ldxr w0, [x2]
		0 c85f7c40 ldxr x0, [x2]
		0 531d7028 lsl w8, w1, #3
		0 1ac92108 lsl w8, w8, w9
		0 d37ef6a0 lsl x0, x21, #2
		0 9ac9214a lsl x10, x10, x9
		0 53107c08 lsr w8, w0, #16
		0 1ac92508 lsr w8, w8, w9
		0 d37ffd00 lsr x0, x8, #63
		0 9ac826a8 lsr x8, x21, x8
		0 1b0d2168 madd w8, w11, w13, w8
		0 9b095508 madd x8, x8, x9, x21
		0 5e0c0401 mov s1, v0.s[1]
		0 12800008 mov w8, #-1
		0 92800008 mov x8, #-1
		0 2f00e400 movi d0, #0
		0 0f000420 movi v0.2s, #1
		0 0f008421 movi v1.4h, #1
		0 0f00e421 movi v1.8b, #1
		0 6f07e7e2 movi v2.2d, #18446744073709551615
		0 0f0167e4 movi v4.2s, #63, lsl #24
		0 72aff008 movk w8, #32640, lsl #16
		0 f2e82408 movk x8, #16672, lsl #48
		0 f2911129 movk x9, #34953
		0 1b0aa120 msub w0, w9, w10, w8
		0 9b17ab01 msub x1, x24, x23, x10
		0 4fa08000 mul v0.4s, v0.4s, v0.s[1]
		0 4ea29c00 mul v0.4s, v0.4s, v2.4s
		0 2f03d7e0 mvni v0.2s, #127, msl #16
		0 2f046400 mvni v0.2s, #128, lsl #24
		0 6f030403 mvni v3.4s, #96
		0 6ee0b800 neg v0.2d, v0.2d
		0 2ea0b800 neg v0.2s, v0.2s
		0 6e205800 not v0.16b, v0.16b
		0 2af85ac5 orn w5, w22, w24, ror #22
		0 2a3b0108 orn w8, w8, w27
		0 2a680c89 orn w9, w4, w8, lsr #3
		0 aa2803f5 orn x21, xzr, x8
		0 0f001423 orr v3.2s, #1
		0 0eb21e45 orr v5.8b, v18.8b, v18.8b
		0 2a0a416a orr w10, w11, w10, lsl #16
		0 2a9842ea orr w10, w23, w24, asr #16
		0 2ad9094d orr w13, w10, w25, ror #2
		0 2a150288 orr w8, w20, w21
		0 32000108 orr w8, w8, #1
		0 2a587508 orr w8, w8, w24, lsr #29
		0 b27e0101 orr x1, x8, #4
		0 aa0a8122 orr x2, x9, x10, lsl #32
		0 aa418128 orr x8, x9, x1, lsr #32
		0 aa080128 orr x8, x9, x8
		0 5ac002a8 rbit w8, w21
		0 dac0018c rbit x12, x12
		0 d65f03c0 ret x30
		0 5ac00929 rev w9, w9
		0 dac00d00 rev x0, x8
		0 5ac0054a rev16 w10, w10
		0 0e600800 rev64 v0.4h, v0.4h
		0 0e200800 rev64 v0.8b, v0.8b
		0 0ea00885 rev64 v5.2s, v4.2s
		0 1aca2d60 ror w0, w11, w10
		0 9ac12c00 ror x0, x0, x1
		0 937d7eb5 sbfiz x21, x21, #3, #32
		0 13000100 sbfx w0, w8, #0, #1
		0 9360bc08 sbfx x8, x0, #32, #16
		0 5e61d800 scvtf d0, d0
		0 9e620020 scvtf d0, x1
		0 1e620103 scvtf d3, w8
		0 5e21d800 scvtf s0, s0
		0 1e220100 scvtf s0, w8
		0 9e220000 scvtf s0, x0
		0 1e02fea1 scvtf s1, w21, #1
		0 0e21d800 scvtf v0.2s, v0.2s
		0 1ac10d08 sdiv w8, w8, w1
		0 9aca0d0b sdiv x11, x8, x10
		0 0f1f5400 shl v0.4h, v0.4h, #15
		0 0f0c5400 shl v0.8b, v0.8b, #4
		0 4f2d5401 shl v1.4s, v0.4s, #13
		0 4f415444 shl v4.2d, v2.2d, #1
		0 9b292040 smaddl x0, w2, w9, x8
		0 0ea16401 smax v1.2s, v0.2s, v1.2s
		0 0ea06c40 smin v0.2s, v2.2s, v0.2s
		0 9b487d28 smulh x8, x9, x8
		0 0f20a421 sshll v1.2d, v1.2s, #0
		0 0f10a4a3 sshll v3.4s, v5.4h, #0
		0 0f300422 sshr v2.2s, v1.2s, #16
		0 c89ffe68 stlr x8, [x19]
		0 089ffc15 stlrb w21, [x0]
		0 8811fc41 stlxr w17, w1, [x2]
		0 c809fe88 stlxr w9, x8, [x20]
		0 6d010400 stp d0, d1, [x0, #16]
		0 6dbc2beb stp d11, d10, [sp, #-64]!
		0 6d0123e9 stp d9, d8, [sp, #16]
		0 adbf07e0 stp q0, q1, [sp, #-32]!
		0 ad808001 stp q1, q0, [x0, #16]!
		0 ad00c7f0 stp q16, q17, [sp, #16]
		0 ac818fe2 stp q2, q3, [sp], #48
		0 ad009405 stp q5, q5, [x0, #16]
		0 ac841987 stp q7, q6, [x12], #128
		0 2dba07e0 stp s0, s1, [sp, #-48]!
		0 2d020400 stp s0, s1, [x0, #16]
		0 2d0547f0 stp s16, s17, [sp, #40]
		0 2c820d22 stp s2, s3, [x9], #16
		0 2d8992c3 stp s3, s4, [x22, #76]!
		0 29020801 stp w1, w2, [x0, #16]
		0 290153f3 stp w19, w20, [sp, #8]
		0 29857ec8 stp w8, wzr, [x22, #40]!
		0 28812509 stp w9, w9, [x8], #8
		0 a9810801 stp x1, x2, [x0, #16]!
		0 a9014ff4 stp x20, x19, [sp, #16]
		0 a881779a stp x26, x29, [x28], #16
		0 a9be57fe stp x30, x21, [sp, #-32]!
		0 a9010408 stp x8, x1, [x0, #16]
		0 fd0003e0 str d0, [sp, #0]
		0 fc008420 str d0, [x1], #8
		0 fd000a80 str d0, [x20, #16]
		0 fc020f00 str d0, [x24, #32]!
		0 fc21d900 str d0, [x8, w1, sxtw #3]
		0 fc2b7ac1 str d1, [x22, x11, lsl #3]
		0 fc1e0fea str d10, [sp, #-32]!
		0 3c9e0fe0 str q0, [sp, #-32]!
		0 3c810c00 str q0, [x0, #16]!
		0 3d800020 str q0, [x1, #0]
		0 3ca96960 str q0, [x11, x9, lsl #0]
		0 3c810420 str q0, [x1], #16
		0 3cb6d900 str q0, [x8, w22, sxtw #4]
		0 3d800ff2 str q18, [sp, #48]
		0 bd001800 str s0, [x0, #24]
		0 bc038ec0 str s0, [x22, #56]!
		0 bc21d900 str s0, [x8, w1, sxtw #2]
		0 bc1fc501 str s1, [x8], #-4
		0 bd0003f0 str s16, [sp, #0]
		0 bc3068c3 str s3, [x6, x16, lsl #0]
		0 bc1f0fe9 str s9, [sp, #-16]!
		0 b8010c01 str w1, [x0, #16]!
		0 b800440a str w10, [x0], #4
		0 b82c590a str w10, [x8, w12, uxtw #2]
		0 b8286802 str w2, [x0, x8, lsl #0]
		0 b821d902 str w2, [x8, w1, sxtw #2]
		0 b81f0ff4 str w20, [sp, #-16]!
		0 b90043e8 str w8, [sp, #64]
		0 b9001a88 str w8, [x20, #24]
		0 f9000280 str x0, [x20, #0]
		0 f8008e80 str x0, [x20, #8]!
		0 f8008720 str x0, [x25], #8
		0 f829790a str x10, [x8, x9, lsl #3]
		0 f821d902 str x2, [x8, w1, sxtw #3]
		0 f8355914 str x20, [x8, w21, uxtw #3]
		0 f81e0ffe str x30, [sp, #-32]!
		0 f9002bfe str x30, [sp, #80]
		0 3828696a strb w10, [x11, x8, lsl #0]
		0 3800154b strb w11, [x10], #1
		0 3821c902 strb w2, [x8, w1, sxtw]
		0 390033e8 strb w8, [sp, #12]
		0 39004288 strb w8, [x20, #16]
		0 38001f68 strb w8, [x27, #1]!
		0 38214909 strb w9, [x8, w1, uxtw]
		0 79001bea strh w10, [sp, #12]
		0 7800254b strh w11, [x10], #2
		0 78002dcc strh w12, [x14, #2]!
		0 78356913 strh w19, [x8, x21, lsl #0]
		0 7821d902 strh w2, [x8, w1, sxtw #1]
		0 782b5ad9 strh w25, [x22, w11, uxtw #1]
		0 79004a68 strh w8, [x19, #36]
		0 fc014000 stur d0, [x0, #20]
		0 fc0043e2 stur d2, [sp, #4]
		0 3c81c3e0 stur q0, [sp, #28]
		0 3c804020 stur q0, [x1, #4]
		0 bc1fc000 stur s0, [x0, #-4]
		0 b81f8008 stur w8, [x0, #-8]
		0 b80013e9 stur w9, [sp, #1]
		0 f80143ea stur x10, [sp, #20]
		0 f8034269 stur x9, [x19, #52]
		0 381f8268 sturb w8, [x19, #-8]
		0 7800d3e8 sturh w8, [sp, #13]
		0 781f8008 sturh w8, [x0, #-8]
		0 88117c41 stxr w17, w1, [x2]
		0 c8117c41 stxr w17, x1, [x2]
		0 08117c30 stxrb w17, w16, [x1]
		0 d14043ff sub sp, sp, #16, lsl #12
		0 d10183ff sub sp, sp, #96
		0 d10043bf sub sp, x29, #16
		0 6ee08440 sub v0.2d, v2.2d, v0.2d
		0 2ea88400 sub v0.2s, v0.2s, v8.2s
		0 4b218100 sub w0, w8, w1, sxtb
		0 4b21a100 sub w0, w8, w1, sxth
		0 4b210100 sub w0, w8, w1, uxtb
		0 4b212100 sub w0, w8, w1, uxth
		0 4b010048 sub w8, w2, w1
		0 4b9646c8 sub w8, w22, w22, asr #17
		0 51000908 sub w8, w8, #2
		0 4b151108 sub w8, w8, w21, lsl #4
		0 51404269 sub w9, w19, #16, lsl #12
		0 4b491d29 sub w9, w9, w9, lsr #7
		0 cb150d00 sub x0, x8, x21, lsl #3
		0 cb5882a1 sub x1, x21, x24, lsr #32
		0 cb3c014a sub x10, x10, w28, uxtb
		0 cb35416b sub x11, x11, w21, uxtw
		0 cb3a22eb sub x11, x23, w26, uxth
		0 d14013f3 sub x19, sp, #4, lsl #12
		0 cb37c2a2 sub x2, x21, w23, sxtw
		0 d10103a2 sub x2, x29, #64
		0 cb354d15 sub x21, x8, w21, uxtw #3
		0 cb090117 sub x23, x8, x9
		0 d11883fa sub x26, sp, #1568
		0 cb2073fb sub x27, sp, x0, lsl #4
		0 cb3b53e8 sub x8, sp, w27, uxtw #4
		0 d1401108 sub x8, x8, #4, lsl #12
		0 cb9707e8 sub x8, xzr, x23, asr #1
		0 cb35c749 sub x9, x26, w21, sxtw #1
		0 cb35a129 sub x9, x9, w21, sxth
		0 6b20011a subs w26, w8, w0, uxtb
		0 71000508 subs w8, w8, #1
		0 6b150108 subs w8, w8, w21
		0 6b890d5f subs wzr, w10, w9, asr #3
		0 7143c11f subs wzr, w8, #240, lsl #12
		0 6b21211f subs wzr, w8, w1, uxth
		0 6b22a11f subs wzr, w8, w2, sxth
		0 6b14051f subs wzr, w8, w20, lsl #1
		0 6b55611f subs wzr, w8, w21, lsr #24
		0 6b2a813f subs wzr, w9, w10, sxtb
		0 eb36c52d subs x13, x9, w22, sxtw #1
		0 f1000694 subs x20, x20, #1
		0 eb354188 subs x8, x12, w21, uxtw
		0 eb090108 subs x8, x8, x9
		0 eb8a103f subs xzr, x1, x10, asr #4
		0 eb09155f subs xzr, x10, x9, lsl #5
		0 eb29c17f subs xzr, x11, w9, sxtw
		0 eb33827f subs xzr, x19, w19, sxtb
		0 eb33a27f subs xzr, x19, w19, sxth
		0 eb28033f subs xzr, x25, w8, uxtb
		0 eb2d20df subs xzr, x6, w13, uxth
		0 f140051f subs xzr, x8, #1, lsl #12
		0 eb48113f subs xzr, x9, x8, lsr #4
		0 13001d09 sxtb w9, w8
		0 93401c00 sxtb x0, w0
		0 13003d09 sxth w9, w8
		0 93403d29 sxth x9, w9
		0 93407ea8 sxtw x8, w21
		12ee95c 37000128 tbnz w8, #0, 19851648
		14c58d4 b7f800a8 tbnz x8, #63, 21780712
		12f0d4c 36000041 tbz w1, #0, 19860820
		14e576c b6f80080 tbz x0, #63, 21911420
		0 4e842842 trn1 v2.4s, v2.4s, v4.4s
		0 531b5d29 ubfiz w9, w9, #5, #24
		0 d37d7ed6 ubfiz x22, x22, #3, #32
		0 53010500 ubfx w0, w8, #1, #1
		0 d3507c29 ubfx x9, x1, #16, #16
		0 7e61d800 ucvtf d0, d0
		0 1e6302c0 ucvtf d0, w22
		0 1e438100 ucvtf d0, w8, #32
		0 9e630000 ucvtf d0, x0
		0 7e21d800 ucvtf s0, s0
		0 1e230100 ucvtf s0, w8
		0 9e230181 ucvtf s1, x12
		0 2e21d800 ucvtf v0.2s, v0.2s
		0 00000000 udf #0
		0 1aca096d udiv w13, w11, w10
		0 9ac90a6a udiv x10, x19, x9
		0 9bb82d4a umaddl x10, w10, w24, x11
		0 2ea16c43 umin v3.2s, v2.2s, v1.2s
		0 0e023caa umov w10, v5.h[0]
		0 0e013cca umov w10, v6.b[0]
		0 0e0c3c6d umov w13, v3.s[1]
		0 4e183c29 umov x9, v1.d[1]
		0 9ba9dd08 umsubl x8, w8, w9, x23
		0 9bc97d08 umulh x8, x8, x9
		0 2f20a400 ushll v0.2d, v0.2s, #0
		0 2f10a400 ushll v0.4s, v0.4h, #0
		0 2f08a400 ushll v0.8h, v0.8b, #0
		0 6f08a401 ushll2 v1.8h, v0.16b, #0
		0 53001c14 uxtb w20, w0
		0 4e411800 uzp1 v0.8h, v0.8h, v1.8h
		0 4e071a84 uzp1 v4.16b, v20.16b, v7.16b
		0 4e801805 uzp1 v5.4s, v0.4s, v0.4s
		0 0e612800 xtn v0.4h, v0.4s
		0 0e212800 xtn v0.8b, v0.8h
		0 0ea128c6 xtn v6.2s, v6.2d
		0 4e212a03 xtn2 v3.16b, v16.8h
		0 4ea128c6 xtn2 v6.4s, v6.2d
		0 4e6128c6 xtn2 v6.8h, v6.4s
		0 0e8b3ab1 zip1 v17.2s, v21.2s, v11.2s
		0 4ec13802 zip1 v2.2d, v0.2d, v1.2d
		""";

	/// <summary>
	/// The samples, decoded.
	/// </summary>
	public static IReadOnlyList<Arm64Code> All { get; } = [.. Lines.Select(l => l.Code)];

	/// <summary>
	/// The samples with their texts.
	/// </summary>
	public static IEnumerable<(Arm64Code Code, string Text)> Lines => Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(' ', 3))
		.Select(p => (Arm64Code.Decode(ulong.Parse(p[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture), uint.Parse(p[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture)), p[2]));
}
