using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;

namespace AssetRipper.Export.Tests.ScriptRecovery;

/// <summary>
/// Tests for <see cref="SerializedCallbackCollector"/>, which finds the UnityEvent callbacks that Just Make It Compile
/// has to keep in its script shells.
/// </summary>
/// <remarks>
/// The structures here hold their strings as <see cref="Utf8String"/>, the way reading a MonoBehaviour stores them.
/// </remarks>
internal class SerializedCallbackCollectorTests
{
	private const string MethodName = "OpenDoor";
	private const string ObjectType = "UnityEngine.GameObject, UnityEngine";

	[Test]
	public async Task PersistentCallReadFromAMonoBehaviourIsCollected()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		IMonoScript script = collection.CreateMonoScript();
		script.ClassName_R = "DoorButton";
		IMonoBehaviour target = collection.CreateMonoBehaviour();
		target.ScriptP = script;
		IMonoBehaviour owner = collection.CreateMonoBehaviour();
		owner.Structure = CreateOwnerStructure(collection, target);

		SerializedCallbackCollector.Result result = SerializedCallbackCollector.Collect(CreateGameData(collection));

		SerializedCallbackCollector.UnityEventCall call = result.UnityEventCalls.Single();
		using (Assert.Multiple())
		{
			await Assert.That(call.MethodName).IsEqualTo(MethodName);
			await Assert.That(call.TargetScript).IsSameReferenceAs(script);
			await Assert.That(call.Mode).IsEqualTo(SerializedCallbackCollector.ListenerMode.Object);
			await Assert.That(call.ObjectArgumentType).IsEqualTo(ObjectType);
		}
	}

	[Test]
	public async Task PersistentCallWithoutAMethodNameIsIgnored()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		IMonoBehaviour target = collection.CreateMonoBehaviour();
		target.ScriptP = collection.CreateMonoScript();
		IMonoBehaviour owner = collection.CreateMonoBehaviour();
		SerializableStructure structure = CreateOwnerStructure(collection, target);
		SingleCall(structure)["m_MethodName"].AsString = Utf8String.Empty;
		owner.Structure = structure;

		SerializedCallbackCollector.Result result = SerializedCallbackCollector.Collect(CreateGameData(collection));

		await Assert.That(result.UnityEventCalls).IsEmpty();
	}

	private static SerializableStructure CreateOwnerStructure(AssetCollection collection, IMonoBehaviour target)
	{
		UnityVersion version = collection.Version;
		SerializableStructure call = (SerializableStructure)new PersistentCallType().CreateInstance(3, version);
		((IPPtr_Object)call["m_Target"].AsAsset).SetAsset(collection, target);
		call["m_MethodName"].AsString = (Utf8String)MethodName;
		call["m_Mode"].AsInt32 = (int)SerializedCallbackCollector.ListenerMode.Object;
		((SerializableStructure)call["m_Arguments"].AsAsset)["m_ObjectArgumentAssemblyTypeName"].AsString = (Utf8String)ObjectType;

		SerializableStructure owner = (SerializableStructure)new OwnerType().CreateInstance(0, version);
		SerializableStructure unityEvent = (SerializableStructure)owner["onClick"].AsAsset;
		SerializableStructure group = (SerializableStructure)unityEvent["m_PersistentCalls"].AsAsset;
		group["m_Calls"].AsAssetArray = [call];
		return owner;
	}

	private static SerializableStructure SingleCall(SerializableStructure owner)
	{
		SerializableStructure unityEvent = (SerializableStructure)owner["onClick"].AsAsset;
		SerializableStructure group = (SerializableStructure)unityEvent["m_PersistentCalls"].AsAsset;
		return (SerializableStructure)group["m_Calls"].AsAssetArray.Single();
	}

	private static GameData CreateGameData(ProcessedAssetCollection collection)
	{
		return new GameData((GameBundle)collection.Bundle, collection.Version, new BaseManager(_ => { }), null);
	}

	private sealed class OwnerType : SerializableType
	{
		public OwnerType() : base("Example", PrimitiveType.Complex, "DoorPanel")
		{
			Fields = [new(new UnityEventType(), 0, "onClick", false)];
			MaxDepth = 5;
		}
	}

	private sealed class UnityEventType : SerializableType
	{
		public UnityEventType() : base("UnityEngine.Events", PrimitiveType.Complex, "UnityEvent")
		{
			Fields = [new(new PersistentCallGroupType(), 0, "m_PersistentCalls", false)];
			MaxDepth = 4;
		}
	}

	private sealed class PersistentCallGroupType : SerializableType
	{
		public PersistentCallGroupType() : base("UnityEngine.Events", PrimitiveType.Complex, "PersistentCallGroup")
		{
			Fields = [new(new PersistentCallType(), 1, "m_Calls", false)];
			MaxDepth = 3;
		}
	}

	private sealed class PersistentCallType : SerializableType
	{
		public PersistentCallType() : base("UnityEngine.Events", PrimitiveType.Complex, "PersistentCall")
		{
			Fields =
			[
				new(SerializablePointerType.Shared, 0, "m_Target", false),
				new(new PrimitiveFieldType(PrimitiveType.String, "string"), 0, "m_MethodName", true),
				new(new PrimitiveFieldType(PrimitiveType.Int, "int"), 0, "m_Mode", false),
				new(new ArgumentCacheType(), 0, "m_Arguments", false),
			];
			MaxDepth = 2;
		}
	}

	private sealed class ArgumentCacheType : SerializableType
	{
		public ArgumentCacheType() : base("UnityEngine.Events", PrimitiveType.Complex, "ArgumentCache")
		{
			Fields = [new(new PrimitiveFieldType(PrimitiveType.String, "string"), 0, "m_ObjectArgumentAssemblyTypeName", true)];
			MaxDepth = 1;
		}
	}

	private sealed class PrimitiveFieldType : SerializableType
	{
		public PrimitiveFieldType(PrimitiveType type, string name) : base(null, type, name)
		{
			MaxDepth = 0;
		}
	}
}
