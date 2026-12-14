using AssetRipper.Primitives;

namespace AssetRipper.SerializationLogic.Tests;

/// <summary>
/// Tests for [SerializeReference] fields that hold UnityEngine.Object references.
/// </summary>
/// <remarks>
/// Unity ignores [SerializeReference] on such fields, directly or in an array or list, and writes ordinary object references.
/// </remarks>
internal class SerializeReferenceObjectFieldTests
{
	// Types named in [Arguments] are internal so that the generated test code can refer to them,
	// and this type is internal because one of them has a field of this type.
	internal class CustomObject : UnityEngine.Object
	{
	}

	[Serializable]
	private class PlainReferencedClass
	{
		public int value;
	}

	private class MonoBehaviourWithObjectReferenceFields : UnityEngine.MonoBehaviour
	{
		[UnityEngine.SerializeReference]
		public UnityEngine.Object? single;

		[UnityEngine.SerializeReference]
		public UnityEngine.GameObject[]? array;

		[UnityEngine.SerializeReference]
		public List<CustomObject>? list;
	}

	internal class MonoBehaviourWithReferencedObject : UnityEngine.MonoBehaviour
	{
		[UnityEngine.SerializeReference]
		public UnityEngine.Object? reference;
	}

	internal class MonoBehaviourWithReferencedCustomObject : UnityEngine.MonoBehaviour
	{
		[UnityEngine.SerializeReference]
		public CustomObject? reference;
	}

	internal class MonoBehaviourWithReferencedMonoBehaviour : UnityEngine.MonoBehaviour
	{
		[UnityEngine.SerializeReference]
		public UnityEngine.MonoBehaviour? reference;
	}

	private class MonoBehaviourWithMixedReferenceFields : UnityEngine.MonoBehaviour
	{
		[UnityEngine.SerializeReference]
		public UnityEngine.Object? objectReference;

		[UnityEngine.SerializeReference]
		public PlainReferencedClass? managedReference;

		[UnityEngine.SerializeReference]
		public List<PlainReferencedClass>? managedReferences;
	}

	[Serializable]
	private class ClassWithReferencedObject
	{
		[UnityEngine.SerializeReference]
		public UnityEngine.Object? reference;
	}

	private class MonoBehaviourWithNestedReferencedObject : UnityEngine.MonoBehaviour
	{
		public ClassWithReferencedObject? nested;
	}

	[Test]
	[Arguments(typeof(MonoBehaviourWithReferencedObject))]
	[Arguments(typeof(MonoBehaviourWithReferencedCustomObject))]
	[Arguments(typeof(MonoBehaviourWithReferencedMonoBehaviour))]
	public async Task ObjectFieldWithSerializeReferenceIsAnObjectReference(Type type)
	{
		SerializableType serializableType = SerializableTypes.Create(type);
		using (Assert.Multiple())
		{
			await Assert.That(serializableType.Fields.Count).IsEqualTo(1);
			await Assert.That(serializableType.Fields[0].Type).IsSameReferenceAs(SerializablePointerType.Shared);
			await Assert.That(serializableType.Fields[0].ArrayDepth).IsEqualTo(0);
		}
	}

	[Test]
	[Arguments("2019.4")]
	[Arguments("6000.0")]
	public async Task ObjectFieldsWithSerializeReferenceAreObjectReferencesInArraysAndLists(string version)
	{
		SerializableType serializableType = SerializableTypes.Create<MonoBehaviourWithObjectReferenceFields>(UnityVersion.Parse(version));
		using (Assert.Multiple())
		{
			await Assert.That(serializableType.Fields.Count).IsEqualTo(3);
			await Assert.That(serializableType.Fields[0].Name).IsEqualTo(nameof(MonoBehaviourWithObjectReferenceFields.single));
			await Assert.That(serializableType.Fields[0].Type).IsSameReferenceAs(SerializablePointerType.Shared);
			await Assert.That(serializableType.Fields[0].ArrayDepth).IsEqualTo(0);
			await Assert.That(serializableType.Fields[1].Name).IsEqualTo(nameof(MonoBehaviourWithObjectReferenceFields.array));
			await Assert.That(serializableType.Fields[1].Type).IsSameReferenceAs(SerializablePointerType.Shared);
			await Assert.That(serializableType.Fields[1].ArrayDepth).IsEqualTo(1);
			await Assert.That(serializableType.Fields[2].Name).IsEqualTo(nameof(MonoBehaviourWithObjectReferenceFields.list));
			await Assert.That(serializableType.Fields[2].Type).IsSameReferenceAs(SerializablePointerType.Shared);
			await Assert.That(serializableType.Fields[2].ArrayDepth).IsEqualTo(1);
		}
	}

	[Test]
	public async Task ObjectFieldsWithSerializeReferenceDoNotAddAManagedReferenceRegistry()
	{
		SerializableType serializableType = SerializableTypes.Create<MonoBehaviourWithObjectReferenceFields>();
		await Assert.That(serializableType.Fields.Any(field => field.Type == ManagedReferenceTypes.Registry)).IsFalse();
	}

	[Test]
	public async Task NestedObjectFieldWithSerializeReferenceDoesNotAddAManagedReferenceRegistry()
	{
		SerializableType serializableType = SerializableTypes.Create<MonoBehaviourWithNestedReferencedObject>();
		using (Assert.Multiple())
		{
			await Assert.That(serializableType.Fields.Count).IsEqualTo(1);
			await Assert.That(serializableType.Fields[0].Type.Fields.Count).IsEqualTo(1);
			await Assert.That(serializableType.Fields[0].Type.Fields[0].Type).IsSameReferenceAs(SerializablePointerType.Shared);
		}
	}

	[Test]
	public async Task PlainClassFieldsWithSerializeReferenceStillHoldManagedReferences()
	{
		SerializableType serializableType = SerializableTypes.Create<MonoBehaviourWithMixedReferenceFields>();
		using (Assert.Multiple())
		{
			await Assert.That(serializableType.Fields.Count).IsEqualTo(4);
			await Assert.That(serializableType.Fields[0].Name).IsEqualTo(nameof(MonoBehaviourWithMixedReferenceFields.objectReference));
			await Assert.That(serializableType.Fields[0].Type).IsSameReferenceAs(SerializablePointerType.Shared);
			await Assert.That(serializableType.Fields[1].Name).IsEqualTo(nameof(MonoBehaviourWithMixedReferenceFields.managedReference));
			await Assert.That(serializableType.Fields[1].Type).IsSameReferenceAs(ManagedReferenceTypes.ManagedReference);
			await Assert.That(serializableType.Fields[1].ArrayDepth).IsEqualTo(0);
			await Assert.That(serializableType.Fields[2].Name).IsEqualTo(nameof(MonoBehaviourWithMixedReferenceFields.managedReferences));
			await Assert.That(serializableType.Fields[2].Type).IsSameReferenceAs(ManagedReferenceTypes.ManagedReference);
			await Assert.That(serializableType.Fields[2].ArrayDepth).IsEqualTo(1);
			await Assert.That(serializableType.Fields[3].Type).IsSameReferenceAs(ManagedReferenceTypes.Registry);
		}
	}
}
