using AsmResolver.DotNet.Cloning;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Primitives;

namespace AssetRipper.SerializationLogic.Tests;

/// <summary>
/// Tests for fields of the Unity 6 engine struct <c>UnityEngine.RenderingLayerMask</c>.
/// </summary>
/// <remarks>
/// Unity serializes the struct natively as its private <c>m_Bits</c> mask, with or without <see cref="SerializableAttribute"/>
/// (Unity 6.0 omits it, later versions add it). Skipping the field, or treating it as a struct without fields, reads 4 bytes too few
/// per field, which made URP's light and decal components fail to load.
/// </remarks>
internal class RenderingLayerMaskSerializationTests
{
	private class LightDataLikeMonoBehaviour : UnityEngine.MonoBehaviour
	{
		[UnityEngine.SerializeField]
		private bool usePipelineSettings;

		[UnityEngine.SerializeField]
		private UnityEngine.RenderingLayerMask renderingLayersMask;

		[UnityEngine.SerializeField]
		private UnityEngine.RenderingLayerMask[]? renderingLayersMasks;

		[UnityEngine.SerializeField]
		private uint renderingLayers;
	}

	[Test]
	public async Task RenderingLayerMaskFieldsAreSerializedWithTheirMask()
	{
		SerializableType serializableType = SerializableTypes.Create<LightDataLikeMonoBehaviour>(new UnityVersion(6000, 0, 79));
		await Assert.That(string.Join(",", serializableType.Fields.Select(field => field.Name)))
			.IsEqualTo("usePipelineSettings,renderingLayersMask,renderingLayersMasks,renderingLayers");

		SerializableType.Field single = serializableType.Fields[1];
		SerializableType.Field array = serializableType.Fields[2];
		using (Assert.Multiple())
		{
			await Assert.That(single.ArrayDepth).IsEqualTo(0);
			await Assert.That(array.ArrayDepth).IsEqualTo(1);
			await Assert.That(array.Type).IsSameReferenceAs(single.Type);
			await AssertIsRenderingLayerMask(single.Type);
			await Assert.That(serializableType.Fields[3].Type.Type).IsEqualTo(PrimitiveType.UInt);
		}
	}

	[Test]
	public async Task SerializableRenderingLayerMaskIsSerializedTheSameWay()
	{
		// Unity 6.3 marks the struct [Serializable] but still keeps the mask in a private field without [SerializeField].
		TypeDefinition holder = SerializableClassGenerator.CreateEmptySerializableClass();
		ModuleDefinition module = holder.DeclaringModule!;
		MemberCloner cloner = new(module);
		cloner.Include(ReferenceAssemblies.GetType<UnityEngine.RenderingLayerMask>());
		TypeDefinition mask = cloner.Clone().ClonedTopLevelTypes.Single();
		mask.IsSerializable = true;
		module.TopLevelTypes.Add(mask);
		holder.Fields.Add(new FieldDefinition("mask", FieldAttributes.Public, new FieldSignature(mask.ToTypeSignature())));

		SerializableType serializableType = SerializableTypes.Create(holder, new UnityVersion(6000, 3, 30));
		await Assert.That(serializableType.Fields.Count).IsEqualTo(1);
		await AssertIsRenderingLayerMask(serializableType.Fields[0].Type);
	}

	[Test]
	[Arguments("UnityEngine", true)]
	[Arguments("UnityEngine.Rendering.HighDefinition", false)]
	[Arguments("Game", false)]
	public async Task OnlyTheEngineStructIsAnEngineStruct(string @namespace, bool expected)
	{
		// HDRP declares its own RenderingLayerMask enum, which is read as an integer.
		await Assert.That(MonoUtils.IsEngineStruct(@namespace, "RenderingLayerMask")).IsEqualTo(expected);
	}

	private static async Task AssertIsRenderingLayerMask(SerializableType type)
	{
		await Assert.That(type.Type).IsEqualTo(PrimitiveType.Complex);
		await Assert.That(type.FullName).IsEqualTo("UnityEngine.RenderingLayerMask");
		await Assert.That(type.IsEngineStruct()).IsTrue();
		await Assert.That(type.Fields.Count).IsEqualTo(1);
		await Assert.That(type.Fields[0].Name).IsEqualTo("m_Bits");
		await Assert.That(type.Fields[0].Type.Type).IsEqualTo(PrimitiveType.UInt);
		await Assert.That(type.Fields[0].ArrayDepth).IsEqualTo(0);
	}
}
