namespace AssetRipper.ShaderDecompiler.Hlsl.Libraries;

/// <summary>
/// The tables of the Unity shader libraries the decompiler can include, built from the libraries' sources by the
/// <c>ShaderLibraryTableGenerator</c> test. Regenerate them instead of editing them.
/// </summary>
/// <remarks>
/// Each layout lists, for Direct3D 11 and no keywords, the global constant buffer and the constant buffers the library
/// declares with every member at its offset, then its resources and samplers in declaration order. The keywords are
/// those that change these declarations. The identifiers are the other names the library defines for any graphics
/// API: functions, types, static constants and macros.
/// </remarks>
internal static class ShaderLibraryTables
{
	/// <summary>
	/// The layout of Core.hlsl of the Universal Render Pipeline 17.0 (Unity 6000.0).
	/// </summary>
	public const string UniversalCore17Layout = """
		cbuffer $Globals 2064
		0 float4 _GlossyEnvironmentColor
		16 float4 _SubtractiveShadowColor
		32 float4 _GlossyEnvironmentCubeMap_HDR
		48 float4 _ScaledScreenParams
		64 float2 _GlobalMipBias
		72 float _AlphaToMaskAvailable
		80 float4 _MainLightPosition
		96 float4 _MainLightColor
		112 float4 _MainLightOcclusionProbes
		128 uint _MainLightLayerMask
		144 float4 _AmbientOcclusionParam
		160 float4 _AdditionalLightsCount
		176 uint _RenderingLayerMaxInt
		180 float _RenderingLayerRcpMaxInt
		192 float4 _ScreenCoordScaleBias
		208 float4 _ScreenSizeOverride
		224 uint _EnableProbeVolumes
		240 float4 _Time
		256 float4 _SinTime
		272 float4 _CosTime
		288 float4 unity_DeltaTime
		304 float4 _TimeParameters
		320 float4 _LastTimeParameters
		336 float3 _WorldSpaceCameraPos
		352 float4 _ProjectionParams
		368 float4 _ScreenParams
		384 float4 _ZBufferParams
		400 float4 unity_OrthoParams
		416 float4 _ScaleBias
		432 float4 _ScaleBiasRt
		448 float4 _RTHandleScale
		464 float4 unity_CameraWorldClipPlanes[6]
		560 float4x4 unity_CameraProjection
		624 float4x4 unity_CameraInvProjection
		688 float4x4 unity_WorldToCamera
		752 float4x4 unity_CameraToWorld
		816 float4x4 glstate_matrix_transpose_modelview0
		880 float4 glstate_lightmodel_ambient
		896 float4 unity_AmbientSky
		912 float4 unity_AmbientEquator
		928 float4 unity_AmbientGround
		944 float4 unity_IndirectSpecColor
		960 float4 unity_FogParams
		976 float4 unity_FogColor
		992 float4x4 glstate_matrix_projection
		1056 float4x4 unity_MatrixV
		1120 float4x4 unity_MatrixInvV
		1184 float4x4 unity_MatrixInvP
		1248 float4x4 unity_MatrixVP
		1312 float4x4 unity_MatrixInvVP
		1376 float4 unity_StereoScaleOffset
		1392 int unity_StereoEyeIndex
		1408 float4 unity_ShadowColor
		1424 float4x4 _PrevViewProjMatrix
		1488 float4x4 _NonJitteredViewProjMatrix
		1552 float4x4 _ViewProjMatrix
		1616 float4x4 _ViewMatrix
		1680 float4x4 _ProjMatrix
		1744 float4x4 _InvViewProjMatrix
		1808 float4x4 _InvViewMatrix
		1872 float4x4 _InvProjMatrix
		1936 float4 _InvProjParam
		1952 float4 _ScreenSize
		1968 float4 _FrustumPlanes[6]
		cbuffer AdditionalLights 24576
		0 float4 _AdditionalLightsPosition[256]
		4096 float4 _AdditionalLightsColor[256]
		8192 float4 _AdditionalLightsAttenuation[256]
		12288 float4 _AdditionalLightsSpotDir[256]
		16384 float4 _AdditionalLightsOcclusionProbes[256]
		20480 float _AdditionalLightsLayerMasks[256]
		cbuffer UnityPerDraw 720
		0 float4x4 unity_ObjectToWorld
		64 float4x4 unity_WorldToObject
		128 float4 unity_LODFade
		144 float4 unity_WorldTransformParams
		160 float4 unity_RenderingLayer
		176 float4 unity_LightData
		192 float4 unity_LightIndices[2]
		224 float4 unity_ProbesOcclusion
		240 float4 unity_SpecCube0_HDR
		256 float4 unity_SpecCube1_HDR
		272 float4 unity_SpecCube0_BoxMax
		288 float4 unity_SpecCube0_BoxMin
		304 float4 unity_SpecCube0_ProbePosition
		320 float4 unity_SpecCube1_BoxMax
		336 float4 unity_SpecCube1_BoxMin
		352 float4 unity_SpecCube1_ProbePosition
		368 float4 unity_LightmapST
		384 float4 unity_DynamicLightmapST
		400 float4 unity_SHAr
		416 float4 unity_SHAg
		432 float4 unity_SHAb
		448 float4 unity_SHBr
		464 float4 unity_SHBg
		480 float4 unity_SHBb
		496 float4 unity_SHC
		512 float4 unity_RendererBounds_Min
		528 float4 unity_RendererBounds_Max
		544 float4x4 unity_MatrixPreviousM
		608 float4x4 unity_MatrixPreviousMI
		672 float4 unity_MotionVectorsParams
		688 float4 unity_SpriteColor
		704 float4 unity_SpriteProps
		sampler SamplerState sampler_PointClamp
		sampler SamplerState sampler_LinearClamp
		sampler SamplerState sampler_TrilinearClamp
		sampler SamplerState sampler_PointRepeat
		sampler SamplerState sampler_LinearRepeat
		sampler SamplerState sampler_TrilinearRepeat
		resource TextureCube _GlossyEnvironmentCubeMap
		sampler SamplerState sampler_GlossyEnvironmentCubeMap
		resource TextureCube unity_SpecCube0
		sampler SamplerState samplerunity_SpecCube0
		resource TextureCube unity_SpecCube1
		sampler SamplerState samplerunity_SpecCube1
		resource Texture2D unity_Lightmap
		sampler SamplerState samplerunity_Lightmap
		resource Texture2DArray unity_Lightmaps
		sampler SamplerState samplerunity_Lightmaps
		resource Texture2D unity_DynamicLightmap
		sampler SamplerState samplerunity_DynamicLightmap
		resource Texture2D unity_LightmapInd
		resource Texture2DArray unity_LightmapsInd
		resource Texture2D unity_DynamicDirectionality
		resource Texture2D unity_ShadowMask
		sampler SamplerState samplerunity_ShadowMask
		resource Texture2DArray unity_ShadowMasks
		sampler SamplerState samplerunity_ShadowMasks
		resource Texture2D unity_MipmapStreaming_DebugTex
		""";

	/// <summary>
	/// The keywords that change the declarations of Core.hlsl of the Universal Render Pipeline 17.0 (Unity 6000.0).
	/// </summary>
	public const string UniversalCore17Keywords = """
		DEBUG_DISPLAY DOTS_INSTANCING_ON HAVE_VFX_MODIFICATION INSTANCING_ON LIGHT_SHADOWS_NO_CBUFFER PROCEDURAL_INSTANCING_ON
		SHADERCONFIG_CS_HLSL STEREO_INSTANCING_ON UNITY_DOTS_INSTANCING_ENABLED UNITY_INSTANCING_ENABLED
		UNITY_PROCEDURAL_INSTANCING_ENABLED UNITY_STEREO_INSTANCING_ENABLED UNITY_STEREO_MULTIVIEW_ENABLED
		UNITY_UNIFIED_SHADER_PRECISION_MODEL USING_STEREO_MATRICES UnityPerDraw _FORWARD_PLUS cbuffer real
		""";

	/// <summary>
	/// The other names Core.hlsl of the Universal Render Pipeline 17.0 (Unity 6000.0) defines.
	/// </summary>
	public const string UniversalCore17Identifiers = """
		ASSIGN_SAMPLER AlphaDiscard AlphaModulate AlphaPremultiply AnyIsInf AnyIsNaN ApplyDepthOffsetPositionInput Avg3
		BitFieldExtract BitFieldExtractSignExtend BitFieldInsert CALCULATE_TEXTURE2D_LOD CALL_MERGE_NAME CBUFFER_END
		CBUFFER_START CENTIMETERS_PER_METER COMPARE_DEVICE_DEPTH_CLOSER COMPARE_DEVICE_DEPTH_CLOSEREQUAL CUBEMAPFACE_NEGATIVE_X
		CUBEMAPFACE_NEGATIVE_Y CUBEMAPFACE_NEGATIVE_Z CUBEMAPFACE_POSITIVE_X CUBEMAPFACE_POSITIVE_Y CUBEMAPFACE_POSITIVE_Z
		ClampToFloat16Max ClearBit CompositeOver ComputeClipSpacePosition ComputeFogFactor ComputeFogFactorZ0ToFar
		ComputeFogIntensity ComputeNormalizedDeviceCoordinates ComputeNormalizedDeviceCoordinatesWithZ ComputeScreenPos
		ComputeTextureLOD ComputeViewSpacePosition ComputeWorldSpacePosition ConstructFloat CopySign CreateTangentToWorld
		CubeMapFaceID DEBUGFULLSCREENMODE_ADDITIONAL_LIGHTS_COOKIE_ATLAS DEBUGFULLSCREENMODE_ADDITIONAL_LIGHTS_SHADOW_MAP
		DEBUGFULLSCREENMODE_DEPTH DEBUGFULLSCREENMODE_MAIN_LIGHT_SHADOW_MAP DEBUGFULLSCREENMODE_MOTION_VECTOR
		DEBUGFULLSCREENMODE_NONE DEBUGFULLSCREENMODE_REFLECTION_PROBE_ATLAS DEBUGFULLSCREENMODE_STP
		DEBUGLIGHTINGFEATUREFLAGS_ADDITIONAL_LIGHTS DEBUGLIGHTINGFEATUREFLAGS_AMBIENT_OCCLUSION
		DEBUGLIGHTINGFEATUREFLAGS_EMISSION DEBUGLIGHTINGFEATUREFLAGS_GLOBAL_ILLUMINATION DEBUGLIGHTINGFEATUREFLAGS_MAIN_LIGHT
		DEBUGLIGHTINGFEATUREFLAGS_NONE DEBUGLIGHTINGFEATUREFLAGS_VERTEX_LIGHTING DEBUGLIGHTINGMODE_GLOBAL_ILLUMINATION
		DEBUGLIGHTINGMODE_LIGHTING_WITHOUT_NORMAL_MAPS DEBUGLIGHTINGMODE_LIGHTING_WITH_NORMAL_MAPS DEBUGLIGHTINGMODE_NONE
		DEBUGLIGHTINGMODE_REFLECTIONS DEBUGLIGHTINGMODE_REFLECTIONS_WITH_SMOOTHNESS DEBUGLIGHTINGMODE_SHADOW_CASCADES
		DEBUGMATERIALMODE_ALBEDO DEBUGMATERIALMODE_ALPHA DEBUGMATERIALMODE_AMBIENT_OCCLUSION DEBUGMATERIALMODE_EMISSION
		DEBUGMATERIALMODE_LIGHTING_COMPLEXITY DEBUGMATERIALMODE_METALLIC DEBUGMATERIALMODE_NONE
		DEBUGMATERIALMODE_NORMAL_TANGENT_SPACE DEBUGMATERIALMODE_NORMAL_WORLD_SPACE DEBUGMATERIALMODE_RENDERING_LAYER_MASKS
		DEBUGMATERIALMODE_SMOOTHNESS DEBUGMATERIALMODE_SPECULAR DEBUGMATERIALMODE_SPRITE_MASK DEBUGMATERIALVALIDATIONMODE_ALBEDO
		DEBUGMATERIALVALIDATIONMODE_METALLIC DEBUGMATERIALVALIDATIONMODE_NONE DEBUGMIPINFOMODE_MIP_COUNT
		DEBUGMIPINFOMODE_MIP_RATIO DEBUGMIPINFOMODE_MIP_STREAMING_ACTIVITY DEBUGMIPINFOMODE_MIP_STREAMING_PERFORMANCE
		DEBUGMIPINFOMODE_MIP_STREAMING_PRIORITY DEBUGMIPINFOMODE_MIP_STREAMING_STATUS DEBUGMIPINFOMODE_NONE
		DEBUGMIPMAPMODETERRAINTEXTURE_CONTROL DEBUGMIPMAPMODETERRAINTEXTURE_LAYER0 DEBUGMIPMAPMODETERRAINTEXTURE_LAYER1
		DEBUGMIPMAPMODETERRAINTEXTURE_LAYER2 DEBUGMIPMAPMODETERRAINTEXTURE_LAYER3 DEBUGMIPMAPSTATUSMODE_MATERIAL
		DEBUGMIPMAPSTATUSMODE_TEXTURE DEBUGPOSTPROCESSINGMODE_AUTO DEBUGPOSTPROCESSINGMODE_DISABLED
		DEBUGPOSTPROCESSINGMODE_ENABLED DEBUGSCENEOVERRIDEMODE_NONE DEBUGSCENEOVERRIDEMODE_OVERDRAW
		DEBUGSCENEOVERRIDEMODE_SHADED_WIREFRAME DEBUGSCENEOVERRIDEMODE_SOLID_WIREFRAME DEBUGSCENEOVERRIDEMODE_WIREFRAME
		DEBUGVALIDATIONMODE_HIGHLIGHT_NAN_INF_NEGATIVE DEBUGVALIDATIONMODE_HIGHLIGHT_OUTSIDE_OF_RANGE DEBUGVALIDATIONMODE_NONE
		DEBUGVERTEXATTRIBUTEMODE_COLOR DEBUGVERTEXATTRIBUTEMODE_NONE DEBUGVERTEXATTRIBUTEMODE_NORMAL
		DEBUGVERTEXATTRIBUTEMODE_TANGENT DEBUGVERTEXATTRIBUTEMODE_TEXCOORD0 DEBUGVERTEXATTRIBUTEMODE_TEXCOORD1
		DEBUGVERTEXATTRIBUTEMODE_TEXCOORD2 DEBUGVERTEXATTRIBUTEMODE_TEXCOORD3 DEBUGVIEWENUMS_CS_HLSL
		DEFAULT_UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO DEFAULT_UNITY_SETUP_INSTANCE_ID
		DEFAULT_UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX DEFAULT_UNITY_TRANSFER_VERTEX_OUTPUT_STEREO
		DEFAULT_UNITY_VERTEX_INPUT_INSTANCE_ID DEFAULT_UNITY_VERTEX_OUTPUT_STEREO DEPTH_OFFSET_SEMANTIC DecodeInfiniteDepth
		DecodeLogarithmicDepth DecodeLogarithmicDepthGeneralized DecodeMeshRenderingLayer DegToRad DirectionToLatLongCoordinate
		EncodeInfiniteDepth EncodeLogarithmicDepth EncodeLogarithmicDepthGeneralized EncodeMeshRenderingLayer Eps_float Eps_half
		FIRST_BIT_LOW FLT_EPS FLT_INF FLT_MAX FLT_MIN FLT_NAN FORCE_VIRTUAL_TEXTURING_OFF FOUR_PI FRAMEBUFFER_INPUT_FLOAT
		FRAMEBUFFER_INPUT_FLOAT_MS FRAMEBUFFER_INPUT_HALF FRAMEBUFFER_INPUT_HALF_MS FRAMEBUFFER_INPUT_INT
		FRAMEBUFFER_INPUT_INT_MS FRAMEBUFFER_INPUT_UINT FRAMEBUFFER_INPUT_UINT_MS FRAMEBUFFER_INPUT_X_FLOAT
		FRAMEBUFFER_INPUT_X_HALF FRAMEBUFFER_INPUT_X_INT FRAMEBUFFER_INPUT_X_UINT FRONT_FACE_SEMANTIC FRONT_FACE_TYPE FastACos
		FastACosPos FastASin FastATan FastATanPos FastAtan2 FastLog2 FastSign GATHER_ALPHA_TEXTURE2D GATHER_ALPHA_TEXTURE2D_X
		GATHER_BLUE_TEXTURE2D GATHER_BLUE_TEXTURE2D_X GATHER_GREEN_TEXTURE2D GATHER_GREEN_TEXTURE2D_X GATHER_RED_TEXTURE2D
		GATHER_RED_TEXTURE2D_X GATHER_TEXTURE2D GATHER_TEXTURE2D_ARRAY GATHER_TEXTURE2D_X GATHER_TEXTURECUBE
		GATHER_TEXTURECUBE_ARRAY GENERATE_INT_FLOAT_1_ARG GET_TEXELSIZE_NAME GLOBAL_CBUFFER_START GLOBAL_RESOURCE
		GLOBAL_TEXTURE2D GLOBAL_TEXTURE2D_ARRAY GLOBAL_TEXTURECUBE_ARRAY GenerateHashedRandomFloat GetAbsolutePositionWS
		GetCameraPositionWS GetCameraRelativePositionWS GetCurrentExposureMultiplier GetCurrentViewPosition
		GetFullScreenTriangleTexCoord GetFullScreenTriangleVertexPosition GetLeftHandedViewSpaceMatrices GetMeshRenderingLayer
		GetMipCount GetNormalizedScreenSpaceUV GetObjectSpaceNormalizeViewDir GetObjectToWorldMatrix GetOddNegativeScale
		GetPositionInput GetPrevObjectToWorldMatrix GetPrevWorldToObjectMatrix GetQuadOffset GetQuadTexCoord
		GetQuadVertexPosition GetScaledScreenParams GetStencilValue GetVertexNormalInputs GetVertexPositionInputs
		GetViewForwardDir GetViewToHClipMatrix GetViewToWorldMatrix GetWorldSpaceNormalizeViewDir GetWorldSpaceViewDir
		GetWorldToHClipMatrix GetWorldToObjectMatrix GetWorldToViewMatrix HALF_EPS HALF_IS_FLOAT HALF_MAX HALF_MIN HALF_MIN_SQRT
		HALF_PI HAS_HALF HDRDEBUGMODE_GAMUT_CLIP HDRDEBUGMODE_GAMUT_VIEW HDRDEBUGMODE_NONE HDRDEBUGMODE_VALUES_ABOVE_PAPER_WHITE
		HasFlag Hash INSTANCEID_SEMANTIC INT_MAX INV_FOUR_PI INV_HALF_PI INV_PI INV_SQRT2 INV_TWO_PI IS_FRONT_VFACE InitRandom
		InitializeInputDataFog InputData InterleavedGradientNoise Inverse IsAlphaDiscardEnabled IsBitSet IsFinite IsFogEnabled
		IsInf IsLightingFeatureEnabled IsNaN IsNormalized IsOnlyAOLightingFeatureEnabled IsPerspectiveProjection
		IsPositiveFinite IsPower2 IsSurfaceTypeOpaque IsSurfaceTypeTransparent JenkinsHash LOAD_FRAMEBUFFER_INPUT
		LOAD_FRAMEBUFFER_INPUT_MS LOAD_FRAMEBUFFER_X_INPUT LOAD_TEXTURE2D LOAD_TEXTURE2D_ARRAY LOAD_TEXTURE2D_ARRAY_LOD
		LOAD_TEXTURE2D_ARRAY_MSAA LOAD_TEXTURE2D_LOD LOAD_TEXTURE2D_MSAA LOAD_TEXTURE2D_X LOAD_TEXTURE2D_X_LOD LOAD_TEXTURE3D
		LOAD_TEXTURE3D_LOD LODDitheringTransition LOG2_E LatlongToDirectionCoordinate Length2 LightData Linear01Depth
		Linear01DepthFromNear LinearDepthToEyeDepth LinearEyeDepth MAX_LIGHTS_PER_TILE MAX_PUNCTUAL_LIGHT_SHADOW_SLICES_IN_UBO
		MAX_REFLECTION_PROBES MAX_TILE_VEC4S MAX_VISIBLE_LIGHTS MAX_VISIBLE_LIGHTS_SSBO MAX_VISIBLE_LIGHTS_UBO
		MAX_VISIBLE_LIGHT_COUNT_DESKTOP MAX_VISIBLE_LIGHT_COUNT_LOW_END_MOBILE MAX_VISIBLE_LIGHT_COUNT_MOBILE MAX_ZBIN_VEC4S
		MERGE_NAME METERS_PER_CENTIMETER METERS_PER_MILLIMETER MILLIMETERS_PER_METER MIP_COUNT_SUPPORTED Mad24 Max3 Max_float
		Max_half Min3 Min_float Min_half MixFog MixFogColor Mul24 NLerp NearlyEqual NearlyEqual_Float NearlyEqual_Half
		NormalizeNormalPerPixel NormalizeNormalPerVertex OptimizeProjectionMatrix OrientationToDirection Orthonormalize
		OutputAlpha PI PIXELVALIDATIONCHANNELS_A PIXELVALIDATIONCHANNELS_B PIXELVALIDATIONCHANNELS_G PIXELVALIDATIONCHANNELS_R
		PIXELVALIDATIONCHANNELS_RGB PI_DIV_FOUR PLATFORM_NEEDS_UNORM_UAV_SPECIFIER PLATFORM_SAMPLE_TEXTURE2D
		PLATFORM_SAMPLE_TEXTURE2D_ARRAY PLATFORM_SAMPLE_TEXTURE2D_ARRAY_BIAS PLATFORM_SAMPLE_TEXTURE2D_ARRAY_GRAD
		PLATFORM_SAMPLE_TEXTURE2D_ARRAY_LOD PLATFORM_SAMPLE_TEXTURE2D_BIAS PLATFORM_SAMPLE_TEXTURE2D_GRAD
		PLATFORM_SAMPLE_TEXTURE2D_LOD PLATFORM_SAMPLE_TEXTURE3D PLATFORM_SAMPLE_TEXTURE3D_LOD PLATFORM_SAMPLE_TEXTURECUBE
		PLATFORM_SAMPLE_TEXTURECUBE_ARRAY PLATFORM_SAMPLE_TEXTURECUBE_ARRAY_BIAS PLATFORM_SAMPLE_TEXTURECUBE_ARRAY_LOD
		PLATFORM_SAMPLE_TEXTURECUBE_BIAS PLATFORM_SAMPLE_TEXTURECUBE_LOD PLATFORM_SUPPORTS_BUFFER_ATOMICS_IN_PIXEL_SHADER
		PLATFORM_SUPPORTS_EXPLICIT_BINDING PLATFORM_SUPPORTS_PRIMITIVE_ID_IN_PIXEL_SHADER PLATFORM_SUPPORT_GATHER PREFER_HALF
		Pack2Byte PackByte PackFloat2To8 PackFloat2To888 PackFloat2To888UInt PackFloatInt PackFloatInt10bit PackFloatInt16bit
		PackFloatInt8bit PackFloatToR8G8 PackFloatToUInt PackHeightmap PackInt PackNormalHemiOctEncode PackNormalMaxComponent
		PackNormalOctQuadEncode PackNormalOctRectEncode PackNormalTetraEncode PackShort PackShortHi PackShortLo PackToLogLuv
		PackToR10G10B10A2 PackToR11G11B10f PackToR5G6B5 PackToR7G7B6 PopMarker PositionInputs PositivePow Pow4 PushMarker
		QuadReadAcrossDiagonal QuadReadAcrossX QuadReadAcrossY QuadReadFloat3AcrossDiagonal QuadReadFloat3AcrossX
		QuadReadFloat3AcrossY QuadReadFloat4AcrossDiagonal QuadReadFloat4AcrossX QuadReadFloat4AcrossY REAL_EPS REAL_IS_HALF
		REAL_MAX REAL_MIN RW_TEXTURE2D RW_TEXTURE2D_ARRAY RW_TEXTURE3D RadToDeg RangeRemap RangeRemapFrom01 Remap Remap01
		Remap01ToHalfTexelCoord Remap10 RemapHalfTexelCoordTo01 RepeatOctahedralUV SAMPLER SAMPLER_CMP SAMPLE_DEPTH_TEXTURE
		SAMPLE_DEPTH_TEXTURE_LOD SAMPLE_TEXTURE2D SAMPLE_TEXTURE2D_ARRAY SAMPLE_TEXTURE2D_ARRAY_BIAS SAMPLE_TEXTURE2D_ARRAY_GRAD
		SAMPLE_TEXTURE2D_ARRAY_LOD SAMPLE_TEXTURE2D_ARRAY_SHADOW SAMPLE_TEXTURE2D_BIAS SAMPLE_TEXTURE2D_GRAD
		SAMPLE_TEXTURE2D_LOD SAMPLE_TEXTURE2D_SHADOW SAMPLE_TEXTURE2D_X SAMPLE_TEXTURE2D_X_LOD SAMPLE_TEXTURE3D
		SAMPLE_TEXTURE3D_LOD SAMPLE_TEXTURECUBE SAMPLE_TEXTURECUBE_ARRAY SAMPLE_TEXTURECUBE_ARRAY_BIAS
		SAMPLE_TEXTURECUBE_ARRAY_LOD SAMPLE_TEXTURECUBE_ARRAY_LOD_ABSTRACT SAMPLE_TEXTURECUBE_ARRAY_SHADOW
		SAMPLE_TEXTURECUBE_BIAS SAMPLE_TEXTURECUBE_LOD SAMPLE_TEXTURECUBE_SHADOW SHADERCONFIG_CS_HLSL SHADERTYPES_CS_HLSL
		SHADER_LIBRARY_VERSION_MAJOR SHADER_LIBRARY_VERSION_MINOR SHADER_TARGET SLICE_ARRAY_INDEX SV_POSITION_QUALIFIERS SafeDiv
		SafeNormalize SafePositivePow SafePositivePow_float SafePositivePow_half SafeSqrt SanitizeFinite SanitizePositiveFinite
		Select4 SetBit SharpenAlpha SinFromCos Smootherstep Smootherstep01 Smoothstep01 SphericalDot Sq Swap TEMPLATE_1_FLT
		TEMPLATE_1_FLT_HALF TEMPLATE_1_HALF TEMPLATE_1_INT TEMPLATE_2_FLT TEMPLATE_2_FLT_HALF TEMPLATE_2_HALF TEMPLATE_2_INT
		TEMPLATE_3_FLT TEMPLATE_3_FLT_HALF TEMPLATE_3_HALF TEMPLATE_3_INT TEMPLATE_SWAP TEXTURE2D TEXTURE2D_ARGS TEXTURE2D_ARRAY
		TEXTURE2D_ARRAY_ARGS TEXTURE2D_ARRAY_FLOAT TEXTURE2D_ARRAY_HALF TEXTURE2D_ARRAY_PARAM TEXTURE2D_ARRAY_SHADOW
		TEXTURE2D_ARRAY_SHADOW_ARGS TEXTURE2D_ARRAY_SHADOW_PARAM TEXTURE2D_FLOAT TEXTURE2D_HALF TEXTURE2D_PARAM TEXTURE2D_SHADOW
		TEXTURE2D_SHADOW_ARGS TEXTURE2D_SHADOW_PARAM TEXTURE2D_X TEXTURE2D_X_ARGS TEXTURE2D_X_FLOAT TEXTURE2D_X_HALF
		TEXTURE2D_X_PARAM TEXTURE3D TEXTURE3D_ARGS TEXTURE3D_FLOAT TEXTURE3D_HALF TEXTURE3D_PARAM TEXTURECUBE TEXTURECUBE_ARGS
		TEXTURECUBE_ARRAY TEXTURECUBE_ARRAY_ABSTRACT TEXTURECUBE_ARRAY_ARGS TEXTURECUBE_ARRAY_ARGS_ABSTRACT
		TEXTURECUBE_ARRAY_FLOAT TEXTURECUBE_ARRAY_HALF TEXTURECUBE_ARRAY_PARAM TEXTURECUBE_ARRAY_PARAM_ABSTRACT
		TEXTURECUBE_ARRAY_SHADOW TEXTURECUBE_ARRAY_SHADOW_ARGS TEXTURECUBE_ARRAY_SHADOW_PARAM TEXTURECUBE_FLOAT TEXTURECUBE_HALF
		TEXTURECUBE_PARAM TEXTURECUBE_SHADOW TEXTURECUBE_SHADOW_ARGS TEXTURECUBE_SHADOW_PARAM TRANSFORM_TEX TWO_PI
		TYPED_TEXTURE2D TYPED_TEXTURE2D_ARRAY TYPED_TEXTURE2D_X TYPED_TEXTURE3D ToggleBit TransformNormalizedScreenUV
		TransformObjectToHClip TransformObjectToTangent TransformObjectToWorld TransformObjectToWorldDir
		TransformObjectToWorldNormal TransformScreenUV TransformTangentToObject TransformTangentToWorld
		TransformTangentToWorldDir TransformViewToWorld TransformViewToWorldDir TransformViewToWorldNormal TransformWViewToHClip
		TransformWorldToHClip TransformWorldToHClipDir TransformWorldToObject TransformWorldToObjectDir
		TransformWorldToObjectNormal TransformWorldToTangent TransformWorldToTangentDir TransformWorldToView
		TransformWorldToViewDir TransformWorldToViewNormal UINT_MAX UNDO_TRANSFORM_TEX UNITY_ACCESS_INSTANCED_PROP
		UNITY_ANY_INSTANCING_ENABLED UNITY_BRANCH UNITY_DEFINE_INSTANCED_PROP UNITY_FLATTEN
		UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO UNITY_INSTANCING_BUFFER_END UNITY_INSTANCING_BUFFER_START
		UNITY_INSTANCING_CBUFFER_SCOPE_BEGIN UNITY_INSTANCING_CBUFFER_SCOPE_END UNITY_INSTANCING_SUPPORT_FLEXIBLE_ARRAY_SIZE
		UNITY_LIGHTMODEL_AMBIENT UNITY_LOOP UNITY_MATRIX_IT_MV UNITY_MATRIX_I_M UNITY_MATRIX_I_P UNITY_MATRIX_I_V
		UNITY_MATRIX_I_VP UNITY_MATRIX_M UNITY_MATRIX_MV UNITY_MATRIX_MVP UNITY_MATRIX_P UNITY_MATRIX_T_MV UNITY_MATRIX_V
		UNITY_MATRIX_VP UNITY_NEAR_CLIP_VALUE UNITY_PREV_MATRIX_I_M UNITY_PREV_MATRIX_M UNITY_RAW_FAR_CLIP_VALUE
		UNITY_REVERSED_Z UNITY_SETUP_DOTS_RENDER_BOUNDS UNITY_SETUP_INSTANCE_ID UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX
		UNITY_SUPPORT_INSTANCING UNITY_SUPPORT_STEREO_INSTANCING UNITY_TRANSFER_INSTANCE_ID UNITY_TRANSFER_VERTEX_OUTPUT_STEREO
		UNITY_UNROLL UNITY_UNROLLX UNITY_UV_STARTS_AT_TOP UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO
		UNITY_Z_0_FAR_FROM_CLIPSPACE USE_FORWARD_PLUS USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA UnityStereoTransformScreenSpaceTex
		Unpack2Byte Unpack888ToFloat2 Unpack888UIntToFloat2 Unpack8ToFloat2 UnpackByte UnpackFloatFromR8G8 UnpackFloatInt
		UnpackFloatInt10bit UnpackFloatInt16bit UnpackFloatInt8bit UnpackFromLogLuv UnpackFromR10G10B10A2 UnpackFromR11G11B10f
		UnpackFromR5G6B5 UnpackFromR7G7B6 UnpackFromR8G8B8A8 UnpackHeightmap UnpackInt UnpackNormal UnpackNormalAG
		UnpackNormalHemiOctEncode UnpackNormalMapRGorAG UnpackNormalMaxComponent UnpackNormalOctQuadEncode
		UnpackNormalOctRectEncode UnpackNormalRGB UnpackNormalRGBNoScale UnpackNormalScale UnpackNormalTetraEncode UnpackQuat
		UnpackShort UnpackUIntToFloat VERSION_EQUAL VERSION_GREATER_EQUAL VERSION_LOWER VERTEXID_SEMANTIC
		VT_GLOBAL_MIP_BIAS_MULTIPLIER VertexNormalInputs VertexPositionInputs WaveReadLaneFirst XorShift ZERO_INITIALIZE
		ZERO_INITIALIZE_ARRAY _FOG_FRAGMENT _InvCameraViewProj half half2 half2x2 half2x3 half3 half3x2 half3x3 half3x4 half4
		half4x3 half4x4 kSurfaceTypeOpaque kSurfaceTypeTransparent k_identity3x3 k_identity4x4 real real2 real2x2 real2x3
		real2x4 real3 real3x2 real3x3 real3x4 real4 real4x3 real4x4 tetraBasisArray tetraBasisNormal unity_SelectionID
		""";

	/// <summary>
	/// The layout of UnityShaderVariables.cginc of Unity 6000.0.
	/// </summary>
	public const string BuiltInVariables6000Layout = """
		cbuffer UnityPerCamera 144
		0 float4 _Time
		16 float4 _SinTime
		32 float4 _CosTime
		48 float4 unity_DeltaTime
		64 float3 _WorldSpaceCameraPos
		80 float4 _ProjectionParams
		96 float4 _ScreenParams
		112 float4 _ZBufferParams
		128 float4 unity_OrthoParams
		cbuffer UnityPerCameraRare 352
		0 float4 unity_CameraWorldClipPlanes[6]
		96 float4x4 unity_CameraProjection
		160 float4x4 unity_CameraInvProjection
		224 float4x4 unity_WorldToCamera
		288 float4x4 unity_CameraToWorld
		cbuffer UnityLighting 768
		0 float4 _WorldSpaceLightPos0
		16 float4 _LightPositionRange
		32 float4 _LightProjectionParams
		48 float4 unity_4LightPosX0
		64 float4 unity_4LightPosY0
		80 float4 unity_4LightPosZ0
		96 float4 unity_4LightAtten0
		112 float4 unity_LightColor[8]
		240 float4 unity_LightPosition[8]
		368 float4 unity_LightAtten[8]
		496 float4 unity_SpotDirection[8]
		624 float4 unity_SHAr
		640 float4 unity_SHAg
		656 float4 unity_SHAb
		672 float4 unity_SHBr
		688 float4 unity_SHBg
		704 float4 unity_SHBb
		720 float4 unity_SHC
		736 float4 unity_OcclusionMaskSelector
		752 float4 unity_ProbesOcclusion
		cbuffer UnityLightingOld 64
		0 float3 unity_LightColor0
		16 float3 unity_LightColor1
		32 float3 unity_LightColor2
		48 float3 unity_LightColor3
		cbuffer UnityShadows 416
		0 float4 unity_ShadowSplitSpheres[4]
		64 float4 unity_ShadowSplitSqRadii
		80 float4 unity_LightShadowBias
		96 float4 _LightSplitsNear
		112 float4 _LightSplitsFar
		128 float4x4 unity_WorldToShadow[4]
		384 float4 _LightShadowData
		400 float4 unity_ShadowFadeCenterAndType
		cbuffer UnityPerDraw 176
		0 float4x4 unity_ObjectToWorld
		64 float4x4 unity_WorldToObject
		128 float4 unity_LODFade
		144 float4 unity_WorldTransformParams
		160 float4 unity_RenderingLayer
		cbuffer UnityPerDrawRare 64
		0 float4x4 glstate_matrix_transpose_modelview0
		cbuffer UnityPerFrame 368
		0 float4 glstate_lightmodel_ambient
		16 float4 unity_AmbientSky
		32 float4 unity_AmbientEquator
		48 float4 unity_AmbientGround
		64 float4 unity_IndirectSpecColor
		80 float4x4 glstate_matrix_projection
		144 float4x4 unity_MatrixV
		208 float4x4 unity_MatrixInvV
		272 float4x4 unity_MatrixVP
		336 int unity_StereoEyeIndex
		352 float4 unity_ShadowColor
		cbuffer UnityFog 32
		0 float4 unity_FogColor
		16 float4 unity_FogParams
		cbuffer UnityLightmaps 32
		0 float4 unity_LightmapST
		16 float4 unity_DynamicLightmapST
		cbuffer UnityReflectionProbes 128
		0 float4 unity_SpecCube0_BoxMax
		16 float4 unity_SpecCube0_BoxMin
		32 float4 unity_SpecCube0_ProbePosition
		48 float4 unity_SpecCube0_HDR
		64 float4 unity_SpecCube1_BoxMax
		80 float4 unity_SpecCube1_BoxMin
		96 float4 unity_SpecCube1_ProbePosition
		112 float4 unity_SpecCube1_HDR
		resource Texture2D unity_Lightmap
		sampler SamplerState samplerunity_Lightmap
		resource Texture2D unity_LightmapInd
		resource Texture2D unity_ShadowMask
		sampler SamplerState samplerunity_ShadowMask
		resource Texture2D unity_DynamicLightmap
		sampler SamplerState samplerunity_DynamicLightmap
		resource Texture2D unity_DynamicDirectionality
		resource Texture2D unity_DynamicNormal
		resource TextureCube unity_SpecCube0
		sampler SamplerState samplerunity_SpecCube0
		resource TextureCube unity_SpecCube1
		""";

	/// <summary>
	/// The keywords that change the declarations of UnityShaderVariables.cginc of Unity 6000.0.
	/// </summary>
	public const string BuiltInVariables6000Keywords = """
		DIRECTIONAL DIRECTIONAL_COOKIE STEREO_CUBEMAP_RENDER_ON STEREO_INSTANCING_ON UNITY_COMPILER_HLSLCC
		UNITY_LIGHT_PROBE_PROXY_VOLUME UNITY_PRETRANSFORM_TO_DISPLAY_ORIENTATION UNITY_SINGLE_PASS_STEREO
		UNITY_STEREO_INSTANCING_ENABLED UNITY_STEREO_MULTIVIEW_ENABLED UNITY_UNIFIED_SHADER_PRECISION_MODEL
		USING_DIRECTIONAL_LIGHT USING_STEREO_MATRICES
		""";

	/// <summary>
	/// The other names UnityShaderVariables.cginc of Unity 6000.0 defines.
	/// </summary>
	public const string BuiltInVariables6000Identifiers = """
		CBUFFER_END CBUFFER_START CBUFFER_START_WITH_BINDING DECL_WITH_BINDING DIRLIGHTMAP_OFF DYNAMICLIGHTMAP_OFF FOGC
		GLOBAL_CBUFFER_END GLOBAL_CBUFFER_START LIGHTMAP_OFF SAMPLER_UNIFORM SAMPLE_DEPTH_CUBE_TEXTURE SAMPLE_DEPTH_TEXTURE
		SAMPLE_DEPTH_TEXTURE_LOD SAMPLE_DEPTH_TEXTURE_PROJ SAMPLE_RAW_DEPTH_TEXTURE SAMPLE_RAW_DEPTH_TEXTURE_LOD
		SAMPLE_RAW_DEPTH_TEXTURE_PROJ SHADOWS_NATIVE SV_Depth SV_Target SV_Target0 SV_Target1 SV_Target2 SV_Target3
		SampleCubeReflection Texture2DArray_float Texture2DArray_half Texture2DMS_float Texture2DMS_half Texture2D_float
		Texture2D_half Texture3D_float Texture3D_half TextureCubeArray_float TextureCubeArray_half TextureCube_float
		TextureCube_half UNITY_ALLOWED_MRT_COUNT UNITY_ALPHA_CHANNEL UNITY_ARGS_TEX2DARRAY UNITY_ARGS_TEX2DARRAY_NOSAMPLER
		UNITY_ARGS_TEXCUBE UNITY_ARGS_TEXCUBEARRAY UNITY_ARGS_TEXCUBEARRAY_NOSAMPLER UNITY_ARGS_TEXCUBE_NOSAMPLER
		UNITY_ATTEN_CHANNEL UNITY_BRANCH UNITY_CAN_COMPILE_TESSELLATION UNITY_COMPILER_HLSL UNITY_COMPILER_HLSLCC
		UNITY_DECLARE_DEPTH_TEXTURE UNITY_DECLARE_DEPTH_TEXTURE_MS UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT
		UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT_MS UNITY_DECLARE_FRAMEBUFFER_INPUT_HALF UNITY_DECLARE_FRAMEBUFFER_INPUT_HALF_MS
		UNITY_DECLARE_FRAMEBUFFER_INPUT_INT UNITY_DECLARE_FRAMEBUFFER_INPUT_INT_MS UNITY_DECLARE_FRAMEBUFFER_INPUT_UINT
		UNITY_DECLARE_FRAMEBUFFER_INPUT_UINT_MS UNITY_DECLARE_SCREENSPACE_SHADOWMAP UNITY_DECLARE_SCREENSPACE_TEXTURE
		UNITY_DECLARE_SHADOWMAP UNITY_DECLARE_TEX2D UNITY_DECLARE_TEX2DARRAY UNITY_DECLARE_TEX2DARRAY_MS
		UNITY_DECLARE_TEX2DARRAY_MS_NOSAMPLER UNITY_DECLARE_TEX2DARRAY_NOSAMPLER UNITY_DECLARE_TEX2D_FLOAT
		UNITY_DECLARE_TEX2D_HALF UNITY_DECLARE_TEX2D_NOSAMPLER UNITY_DECLARE_TEX2D_NOSAMPLER_FLOAT
		UNITY_DECLARE_TEX2D_NOSAMPLER_HALF UNITY_DECLARE_TEX2D_NOSAMPLER_INT UNITY_DECLARE_TEX2D_NOSAMPLER_UINT
		UNITY_DECLARE_TEX3D UNITY_DECLARE_TEX3D_FLOAT UNITY_DECLARE_TEX3D_HALF UNITY_DECLARE_TEX3D_NOSAMPLER
		UNITY_DECLARE_TEXCUBE UNITY_DECLARE_TEXCUBEARRAY UNITY_DECLARE_TEXCUBEARRAY_NOSAMPLER UNITY_DECLARE_TEXCUBE_NOSAMPLER
		UNITY_DECLARE_TEXCUBE_SHADOWMAP UNITY_DISPLAY_ORIENTATION_PRETRANSFORM UNITY_DISPLAY_ORIENTATION_PRETRANSFORM_0
		UNITY_DISPLAY_ORIENTATION_PRETRANSFORM_180 UNITY_DISPLAY_ORIENTATION_PRETRANSFORM_270
		UNITY_DISPLAY_ORIENTATION_PRETRANSFORM_90 UNITY_FASTOPT UNITY_FAST_COHERENT_DYNAMIC_BRANCHING UNITY_FIXED_IS_HALF
		UNITY_FLATTEN UNITY_INITIALIZE_OUTPUT UNITY_LIGHTMODEL_AMBIENT UNITY_LIGHT_PROBE_PROXY_VOLUME UNITY_LOOP
		UNITY_MATRIX_IT_MV UNITY_MATRIX_I_V UNITY_MATRIX_M UNITY_MATRIX_MV UNITY_MATRIX_MVP UNITY_MATRIX_P UNITY_MATRIX_TEXTURE0
		UNITY_MATRIX_TEXTURE1 UNITY_MATRIX_TEXTURE2 UNITY_MATRIX_TEXTURE3 UNITY_MATRIX_T_MV UNITY_MATRIX_V UNITY_MATRIX_VP
		UNITY_NEAR_CLIP_VALUE UNITY_PASS_TEX2DARRAY UNITY_PASS_TEX2DARRAY_NOSAMPLER UNITY_PASS_TEXCUBE UNITY_PASS_TEXCUBEARRAY
		UNITY_PASS_TEXCUBEARRAY_NOSAMPLER UNITY_PASS_TEXCUBE_NOSAMPLER UNITY_PASS_TEXCUBE_SAMPLER UNITY_PASS_TEXCUBE_SAMPLER_LOD
		UNITY_POSITION UNITY_PROJ_COORD UNITY_READ_FRAMEBUFFER_INPUT UNITY_READ_FRAMEBUFFER_INPUT_MS
		UNITY_REQUIRE_ADVANCED_BLEND UNITY_REVERSED_Z UNITY_SAMPLE_1CHANNEL UNITY_SAMPLE_DEPTH UNITY_SAMPLE_SCREENSPACE_TEXTURE
		UNITY_SAMPLE_SCREEN_SHADOW UNITY_SAMPLE_SHADOW UNITY_SAMPLE_SHADOW_PROJ UNITY_SAMPLE_TEX2D UNITY_SAMPLE_TEX2DARRAY
		UNITY_SAMPLE_TEX2DARRAY_LOD UNITY_SAMPLE_TEX2DARRAY_SAMPLER UNITY_SAMPLE_TEX2DARRAY_SAMPLER_LOD UNITY_SAMPLE_TEX2D_LOD
		UNITY_SAMPLE_TEX2D_SAMPLER UNITY_SAMPLE_TEX2D_SAMPLER_LOD UNITY_SAMPLE_TEX3D UNITY_SAMPLE_TEX3D_LOD
		UNITY_SAMPLE_TEX3D_SAMPLER UNITY_SAMPLE_TEX3D_SAMPLER_LOD UNITY_SAMPLE_TEXCUBE UNITY_SAMPLE_TEXCUBEARRAY
		UNITY_SAMPLE_TEXCUBEARRAY_LOD UNITY_SAMPLE_TEXCUBEARRAY_SAMPLER UNITY_SAMPLE_TEXCUBEARRAY_SAMPLER_LOD
		UNITY_SAMPLE_TEXCUBE_LOD UNITY_SAMPLE_TEXCUBE_SAMPLER UNITY_SAMPLE_TEXCUBE_SAMPLER_LOD UNITY_SAMPLE_TEXCUBE_SHADOW
		UNITY_SEPARATE_TEXTURE_SAMPLER UNITY_SM40_PLUS_PLATFORM UNITY_UNROLL UNITY_USE_RGBA_FOR_POINT_SHADOWS
		UNITY_UV_STARTS_AT_TOP UNITY_VPOS_TYPE UNITY_domain UNITY_outputcontrolpoints UNITY_outputtopology UNITY_partitioning
		UNITY_patchconstantfunc WPOS fixed fixed2 fixed2x2 fixed3 fixed3x3 fixed4 fixed4x4 half half2 half2x2 half3 half3x3
		half4 half4x4 min10float min10float2 min10float3 min10float4 min16float min16float2 min16float3 min16float4
		sampler1D_float sampler1D_half sampler2D_float sampler2D_half sampler3D_float sampler3D_half samplerCUBE_float
		samplerCUBE_half samplerRECT texRECT texRECTbias texRECTlod texRECTproj unity_MatrixITMV unity_MatrixMV unity_MatrixMVP
		unity_MatrixTMV
		""";

}
