using AssetRipper.ShaderDecompiler.Hlsl.Naming;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Naming;

/// <summary>
/// Tests for the rules that recognize values from what they are computed from, and for the identifiers they produce.
/// </summary>
internal class HlslNameRulesTests
{
	[Test]
	[Arguments("positionOS,unity_ObjectToWorld", "positionWS")]
	[Arguments("positionOS,unity_ObjectToWorld,unity_MatrixVP", "positionCS")]
	[Arguments("positionWS,unity_MatrixVP", "positionCS")]
	[Arguments("normalOS,unity_WorldToObject", "normalWS")]
	[Arguments("tangentOS,unity_ObjectToWorld", "tangentWS")]
	[Arguments("normalOS,tangentOS,unity_ObjectToWorld,unity_WorldTransformParams", "bitangentWS")]
	[Arguments("_WorldSpaceCameraPos,positionWS", "viewDirWS")]
	[Arguments("_MainLightWorldToShadow,positionWS", "shadowCoord")]
	[Arguments("uv0,_MainTex_ST", "uv")]
	[Arguments("uv0,_BumpMap_ST", "bumpMapUV")]
	[Arguments("uv1,unity_LightmapST", "lightmapUV")]
	[Arguments("unity_FogParams,positionOS,unity_ObjectToWorld,unity_MatrixVP", "fogFactor")]
	[Arguments("unity_SHAr,unity_SHAg,unity_SHAb,normalWS", "ambientSH")]
	public async Task ValuesComputedFromExactlyTheirInputsAreRecognized(string tags, string expected)
	{
		await Assert.That(HlslNameRules.Classify(Tags(tags))).IsEqualTo(expected);
	}

	[Test]
	[Arguments("positionOS,unity_ObjectToWorld,_Time")]
	[Arguments("normalOS,unity_WorldToObject,resource:_MainTex")]
	[Arguments("uv0,uv1")]
	[Arguments("_SomeParameter")]
	public async Task ValuesThatMixInAnythingElseAreNotNamed(string tags)
	{
		await Assert.That(HlslNameRules.Classify(Tags(tags))).IsNull();
	}

	[Test]
	public async Task ScalarsAreNotNamedLikeVectors()
	{
		using (Assert.Multiple())
		{
			await Assert.That(HlslNameRules.MinimumWidth("positionWS")).IsEqualTo(3);
			await Assert.That(HlslNameRules.MinimumWidth("uv")).IsEqualTo(2);
			await Assert.That(HlslNameRules.MinimumWidth("fogFactor")).IsEqualTo(1);
		}
	}

	[Test]
	public async Task LightingDotProductsAndNormalizedVectorsAreNamed()
	{
		using (Assert.Multiple())
		{
			await Assert.That(HlslNameRules.DotProduct('L', 'N')).IsEqualTo("NdotL");
			await Assert.That(HlslNameRules.DotProduct('H', 'N')).IsEqualTo("NdotH");
			await Assert.That(HlslNameRules.DotProduct('N', 'N')).IsNull();
			await Assert.That(HlslNameRules.GetLightingRole("_MainLightPosition")).IsEqualTo('L');
			await Assert.That(HlslNameRules.Normalized("lightVectorWS")).IsEqualTo("lightDirWS");
			await Assert.That(HlslNameRules.ResourceValue("_MainTex", "Sample", true)).IsEqualTo("baseColor");
			await Assert.That(HlslNameRules.ResourceValue("_MainTex", "Sample", false)).IsEqualTo("mainTexSample");
			await Assert.That(HlslNameRules.ResourceValue("_CameraDepthTexture", "Texel", true)).IsEqualTo("cameraDepthTextureTexel");
		}
	}

	[Test]
	[Arguments("_MainTex", "mainTex")]
	[Arguments("unity_SpecCube0", "specCube0")]
	[Arguments("_MASK", "mask")]
	[Arguments("_Bloom_Texture", "bloomTexture")]
	[Arguments("_2D", "d")]
	[Arguments("_GUIClipTexture", "guiClipTexture")]
	[Arguments("_SAOcclusionTexture", "saOcclusionTexture")]
	public async Task PropertyNamesBecomeCamelCase(string name, string expected)
	{
		await Assert.That(HlslIdentifiers.ToCamelCase(name)).IsEqualTo(expected);
	}

	[Test]
	public async Task UniqueNamesAvoidKeywordsMacrosAndNamesInUse()
	{
		HashSet<string> used = new(["baseColor"], StringComparer.Ordinal);

		using (Assert.Multiple())
		{
			await Assert.That(HlslIdentifiers.MakeUnique("baseColor", used)).IsEqualTo("baseColor2");
			await Assert.That(HlslIdentifiers.MakeUnique("sample", used)).IsEqualTo("sample_").Because("sample is an HLSL keyword");
			await Assert.That(HlslIdentifiers.MakeUnique("x", used)).IsEqualTo("x_").Because("Unity's libraries define a macro x");
			await Assert.That(HlslIdentifiers.MakeUnique("half4", used)).IsEqualTo("half4_");
			await Assert.That(HlslIdentifiers.MakeUnique("normalWS", used)).IsEqualTo("normalWS");
			await Assert.That(used).Contains("normalWS");
		}
	}

	[Test]
	[Arguments("tetraBasisNormal")]
	[Arguments("kSurfaceTypeOpaque")]
	[Arguments("glstate_lightmodel_ambient")]
	public async Task NamesTheIncludableLibrariesDefineAreReserved(string name)
	{
		// A local named like a name of the library would keep a pass from including it (see HlslDeclarationBuilder).
		HashSet<string> used = new(StringComparer.Ordinal);

		using (Assert.Multiple())
		{
			await Assert.That(HlslIdentifiers.IsReserved(name)).IsTrue();
			await Assert.That(HlslIdentifiers.MakeUnique(name, used)).IsEqualTo(name + "_");
		}
	}

	[Test]
	[Arguments("unity_ObjectToWorld", "unity_ObjectToWorld")]
	[Arguments("_MainLightWorldToShadow[0]", "_MainLightWorldToShadow")]
	[Arguments("_AdditionalLightsPosition[asuint(itmp2.w) / 1]", "_AdditionalLightsPosition")]
	[Arguments("unity_Builtins0Array[asuint(tmp0.x) / 8].unity_ObjectToWorldArray", "unity_ObjectToWorld")]
	public async Task ParameterTagsLeaveOutIndicesAndInstancingArrays(string name, string expected)
	{
		await Assert.That(HlslValueTags.GetParameterTag(name)).IsEqualTo(expected);
	}

	private static HashSet<string> Tags(string tags)
	{
		return new HashSet<string>(tags.Split(','), StringComparer.Ordinal);
	}
}
