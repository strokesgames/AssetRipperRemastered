using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Validation;
using System.Globalization;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Checks the normal map helpers against the ways Unity's code reads normal maps, by letting d3dcompiler_47 fold the helper and
/// the reader into constants.
/// </summary>
/// <remarks>
/// The normal is (0.48, 0.6, 0.64). Direct3D stores it as DXT5nm (1, y, 1, x) or BC5 (x, y, 0, 1), with each component mapped to
/// 0..1. The readers are the three in UnityCG.cginc: the RGB form (UNITY_NO_DXT5nm), UnpackNormalmapRGorAG (red times alpha) and
/// UnpackNormalDXT5nm (x from alpha, UNITY_ASTC_NORMALMAP_ENCODING).
/// </remarks>
internal class NormalMapSamplesTests
{
	private const string Dxt5nm = "float4(1.0, 0.8, 1.0, 0.74)";
	private const string Bc5 = "float4(0.74, 0.8, 0.0, 1.0)";

	private const string RgbReader = "s.xyz * 2.0 - 1.0";
	private const string RedTimesAlphaReader = "UnpackNormalmapRGorAG(s)";
	private const string AlphaReader = "UnpackNormalDXT5nm(s)";

	private const string Readers = """
		float3 UnpackNormalmapRGorAG(float4 packednormal)
		{
			packednormal.x *= packednormal.w;
			float3 normal;
			normal.xy = packednormal.xy * 2 - 1;
			normal.z = sqrt(1 - saturate(dot(normal.xy, normal.xy)));
			return normal;
		}
		float3 UnpackNormalDXT5nm(float4 packednormal)
		{
			float3 normal;
			normal.xy = packednormal.wy * 2 - 1;
			normal.z = sqrt(1 - saturate(dot(normal.xy, normal.xy)));
			return normal;
		}
		""";

	/// <summary>
	/// Each helper with each storage and each reader it serves: <see cref="NormalMapSamples.Rgb"/> the RGB form and red times
	/// alpha, <see cref="NormalMapSamples.Mobile"/> the RGB form and x from alpha.
	/// </summary>
	public static IEnumerable<(string Helper, string Stored, string Reader)> SupportedReaders()
	{
		foreach (string stored in (string[])[Dxt5nm, Bc5])
		{
			yield return (NormalMapSamples.Rgb, stored, RgbReader);
			yield return (NormalMapSamples.Rgb, stored, RedTimesAlphaReader);
			yield return (NormalMapSamples.Mobile, stored, RgbReader);
			yield return (NormalMapSamples.Mobile, stored, AlphaReader);
		}
	}

	[Test]
	[MethodDataSource(nameof(SupportedReaders))]
	public async Task HelpersGiveTheirReadersTheStoredNormal(string helper, string stored, string reader)
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string name = helper == NormalMapSamples.Rgb ? NormalMapSamples.RgbName : NormalMapSamples.MobileName;

		float[] normal = Evaluate(helper, $"{name}({stored})", reader);

		using (Assert.Multiple())
		{
			await Assert.That(normal[0]).IsCloseTo(0.48f, 1e-4f);
			await Assert.That(normal[1]).IsCloseTo(0.6f, 1e-4f);
			await Assert.That(normal[2]).IsCloseTo(0.64f, 1e-4f);
		}
	}

	[Test]
	public async Task NoSingleFormServesEveryReader()
	{
		// Red has to be x for the RGB form and alpha has to be x for the alpha reader, so red times alpha is x squared.
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);

		float[] mobile = Evaluate(NormalMapSamples.Mobile, $"{NormalMapSamples.MobileName}({Bc5})", RedTimesAlphaReader);
		float[] rgb = Evaluate(NormalMapSamples.Rgb, $"{NormalMapSamples.RgbName}({Bc5})", AlphaReader);

		using (Assert.Multiple())
		{
			await Assert.That(Math.Abs(mobile[0] - 0.48f)).IsGreaterThan(0.1f);
			await Assert.That(Math.Abs(rgb[0] - 0.48f)).IsGreaterThan(0.1f);
		}
	}

	/// <summary>
	/// Compiles a pixel shader that returns <paramref name="reader"/> applied to <paramref name="sample"/> and reads the constant
	/// the compiler folded it into.
	/// </summary>
	private static float[] Evaluate(string helper, string sample, string reader)
	{
		string source = $$"""
			{{helper}}
			{{Readers}}
			float4 frag() : SV_Target
			{
				float4 s = {{sample}};
				return float4({{reader}}, 0.0);
			}
			""";
		DxbcContainer container = ShaderRoundTrip.Compile(source, "frag", "ps_4_0");
		float?[] components = new float?[4];
		foreach (ShdrInstruction instruction in container.Program.Instructions.Where(i => i.Opcode == Opcode.mov))
		{
			ShdrOperand destination = instruction.Operands[0];
			ShdrOperand value = instruction.Operands[1];
			if (destination.Type != Operand.Output || value.Type != Operand.Immediate32)
			{
				throw new InvalidOperationException($"The compiler did not fold the expression: {instruction}");
			}
			foreach (int component in destination.Swizzle)
			{
				components[component] = BitConverter.UInt32BitsToSingle(value.ImmediateBits[value.ImmediateBits.Length == 1 ? 0 : component]);
			}
		}
		if (container.Program.Instructions.Any(i => !i.IsDeclaration && i.Opcode is not (Opcode.mov or Opcode.ret)))
		{
			throw new InvalidOperationException("The compiler did not fold the expression: " + string.Join("; ", container.Program.Instructions.Select(i => i.ToString())));
		}
		return [.. components.Select((c, i) => c ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Component {i} was not written.")))];
	}
}
