using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for the fixed-function built-ins of GLSLPROGRAM shaders (gl_Vertex, ftransform(), gl_TexCoord, gl_FrontColor and the
/// matrices), which become attributes, varyings and Unity uniforms.
/// </summary>
internal class GlesLegacyBuiltinTests
{
	/// <summary>
	/// A GLSLPROGRAM written with the fixed-function built-ins, as old shaders are, without Unity's own mapping of them.
	/// </summary>
	private const string LegacyVertex = """
		#version 120
		uniform vec4 _MainTex_ST;
		void main()
		{
		    gl_Position = ftransform();
		    gl_TexCoord[0] = gl_MultiTexCoord0 * vec4(_MainTex_ST.xy, 1.0, 1.0);
		    gl_FrontColor = gl_Color;
		    vec3 n = gl_NormalMatrix * gl_Normal;
		    gl_TexCoord[1] = vec4(n, 0.0);
		}
		""";

	private const string LegacyFragment = """
		#version 120
		uniform sampler2D _MainTex;
		void main()
		{
		    gl_FragColor = texture2D(_MainTex, gl_TexCoord[0].xy) * gl_Color + gl_TexCoord[1] * 0.1;
		}
		""";

	[Test]
	public async Task FixedFunctionBuiltinsBecomeAttributesVaryingsAndUnityMatrices()
	{
		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(LegacyVertex, LegacyFragment));
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("struct appdata\n{\n\tfloat4 positionOS : POSITION;\n\tfloat3 normalOS : NORMAL;\n\tfloat4 color : COLOR0;\n\tfloat4 uv0 : TEXCOORD0;\n};");
			await Assert.That(program.Code).Contains("struct v2f\n{\n\tfloat4 positionCS : SV_POSITION;\n\tfloat4 color : COLOR0;\n\tfloat4 texcoord[2] : TEXCOORD0;\n};");
			await Assert.That(program.Code).Contains("o.positionCS = mul(v.positionOS, mul(transpose(unity_ObjectToWorld), transpose(unity_MatrixVP)));");
			await Assert.That(program.Code).Contains("o.color = v.color;");
			await Assert.That(program.Code).Contains("float3 n = mul(v.normalOS, transpose((float3x3)mul(transpose(unity_MatrixInvV), transpose(unity_WorldToObject))));");
			await Assert.That(program.Code).Contains("o.color = _MainTex.Sample(sampler_MainTex, i.texcoord[0].xy) * i.color + i.texcoord[1] * 0.1;");
			foreach (string uniform in (string[])["unity_ObjectToWorld", "unity_MatrixVP", "unity_WorldToObject", "unity_MatrixInvV"])
			{
				await Assert.That(source).Contains($"float4x4 {uniform};");
			}
			await Assert.That(program.VertexIssues).IsEmpty();
			await GlesTestCompiler.AssertCompiles(program);
		}

		// The same shader written in HLSL has the same stage interfaces.
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string reference = """
			float4x4 unity_ObjectToWorld;
			float4x4 unity_WorldToObject;
			float4x4 unity_MatrixVP;
			float4x4 unity_MatrixInvV;
			float4 _MainTex_ST;
			Texture2D _MainTex;
			SamplerState sampler_MainTex;
			struct v2f { float4 position : SV_POSITION; float4 color : COLOR0; float4 texcoord[2] : TEXCOORD0; };
			v2f vert(float4 vertex : POSITION, float3 normal : NORMAL, float4 color : COLOR0, float4 texcoord : TEXCOORD0)
			{
				v2f o;
				o.position = mul(mul(unity_MatrixVP, unity_ObjectToWorld), vertex);
				o.texcoord[0] = texcoord * float4(_MainTex_ST.xy, 1.0, 1.0);
				o.color = color;
				o.texcoord[1] = float4(mul((float3x3)mul(unity_WorldToObject, unity_MatrixInvV), normal), 0.0);
				return o;
			}
			float4 frag(v2f i) : SV_Target0 { return _MainTex.Sample(sampler_MainTex, i.texcoord[0].xy) * i.color + i.texcoord[1] * 0.1; }
			""";
		(string Entry, string Profile)[] stages = [("vert", "vs_4_0"), ("frag", "ps_4_0")];
		foreach ((string entry, string profile) in stages)
		{
			ProgramMatch match = ProgramComparer.Compare(ShaderRoundTrip.Compile(reference, entry, profile), ShaderRoundTrip.Compile(source, entry, profile), new());
			await Assert.That(match.InputSignatureMatches && match.OutputSignatureMatches).IsTrue().Because($"{entry}: {string.Join("; ", match.Mismatches)}");
		}
	}

	[Test]
	public async Task UnitysOwnMappingIsKept()
	{
		// When the program maps a built-in itself, the mapping here does not add another declaration.
		string vertex = """
			#version 100
			#define gl_Vertex _glesVertex
			attribute vec4 _glesVertex;
			uniform mat4 unity_ObjectToWorld;
			uniform mat4 unity_MatrixVP;
			#define gl_ModelViewProjectionMatrix (unity_MatrixVP * unity_ObjectToWorld)
			void main()
			{
			    gl_Position = ftransform();
			}
			""";
		string fragment = "#version 100\nprecision mediump float;\nvoid main() { gl_FragColor = vec4(1.0); }";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("struct appdata\n{\n\tfloat4 positionOS : POSITION;\n};");
			await Assert.That(program.Code).Contains("o.positionCS = mul(v.positionOS, mul(transpose(unity_ObjectToWorld), transpose(unity_MatrixVP)));");
			await Assert.That(program.Declarations.Count(d => d.Name == "unity_ObjectToWorld")).IsEqualTo(1);
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task ComputedTexCoordIndicesUseEightElements()
	{
		string vertex = """
			#version 120
			uniform int _Count;
			void main()
			{
			    gl_Position = gl_Vertex;
			    for (int k = 0; k < _Count; k++) { gl_TexCoord[k] = gl_MultiTexCoord0 * float(k); }
			}
			""";
		string fragment = "#version 120\nvoid main() { gl_FragColor = gl_TexCoord[3]; }";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("\tfloat4 texcoord[8] : TEXCOORD0;");
			await Assert.That(program.Code).Contains("o.color = i.texcoord[3];");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	[Arguments("gl_TexCoord[k + 1]", "gl_TexCoord[ 2 ]", 8)]
	[Arguments("gl_TexCoord[ k ]", "gl_TexCoord[3]", 8)]
	[Arguments("gl_TexCoord[ 1 ]", "gl_TexCoord[ 2 ]", 3)]
	public async Task SubscriptsWithSpacesAreCounted(string written, string read, int length)
	{
		string vertex = $$"""
			#version 120
			void main()
			{
			    gl_Position = gl_Vertex;
			    for (int k = 0; k < 2; k++) { {{written}} = gl_MultiTexCoord0 * float(k); }
			}
			""";
		string fragment = $"#version 120\nvoid main() {{ gl_FragColor = {read}; }}";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains($"\tfloat4 texcoord[{length}] : TEXCOORD0;");
			await Assert.That(program.VertexIssues).IsEmpty();
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task BuiltinsWithoutADirect3DCounterpartAreRejected()
	{
		string vertex = "#version 120\nvoid main() { gl_Position = ftransform(); gl_ClipVertex = gl_ModelViewMatrix * gl_Vertex; }";
		string fragment = "#version 120\nvoid main() { gl_FragColor = vec4(1.0); }";

		await Assert.That(() => GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment))).Throws<GlslTranslationException>().WithMessageContaining("gl_ClipVertex", StringComparison.Ordinal);
	}
}
