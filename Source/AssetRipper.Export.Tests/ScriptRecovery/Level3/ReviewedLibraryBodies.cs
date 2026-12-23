using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// The bodies of the class library, the engine and the packages that are right although the comparison calls them different, each with the
/// builds in which that happens. Somebody has read every one of them next to its original.
/// </summary>
internal static class ReviewedLibraryBodies
{
	private const string Windows2022 = "2022.3.62f3 Windows";
	private const string Android2022 = "2022.3.62f3";
	private const string Android6000 = "6000.0.79f1";
	private const string Android2021 = "2021.3.58f1";
	private const string Android6003 = "6000.3.1f1";
	private const string Arm2022 = "2022.3.62f3 ARM64";

	private const string HasFlag = "IL2CPP has its own code for Enum.HasFlag, which compares bits and creates no objects";
	private const string LateCast = "IL2CPP makes a cast where its result is used, which is after an index check, a null check or a call here";
	private const string LateIndexCheck = "IL2CPP checks the index of an element whose address it hands over after it has computed the other arguments of the call";
	private const string LittleEndian = "BitConverter.IsLittleEndian is true on every platform of Unity, so only one of the two ways is left";
	private const string NegativeNaN = "it has -x for x * -1, which are the same but for the sign of a NaN";
	private const string NullCheckOnly = "it reads the number of cameras and forgets it, which only does the null check with which the next method starts";
	private const string OtherOperator = "it has !(a != b) for a == b, or the other way round";
	private const string QuietGetter = "a getter that only reads a field is called at another time, or once instead of twice";
	private const string RandomTrees = "the loops are put together in another way. 1.2 million runs of each version in random trees gave the same element as the original";
	private const string SameField = "two properties or methods return or set the same field, and it uses the other one";
	private const string UnusedCast = "IL2CPP leaves out a cast whose result nobody uses";

	public static ImmutableArray<ReviewedBody> All { get; } =
	[
		new("Mono.Math.BigInteger Mono.Math.BigInteger::op_Multiply(Mono.Math.BigInteger, System.Int32)", "both conversions make the same number of 0", Windows2022),
		new("Newtonsoft.Json.Linq.JProperty Newtonsoft.Json.Linq.JContainer::ReadProperty(Newtonsoft.Json.JsonReader, Newtonsoft.Json.Linq.JsonLoadSettings, Newtonsoft.Json.IJsonLineInfo, Newtonsoft.Json.Linq.JContainer)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("Newtonsoft.Json.Linq.JToken Newtonsoft.Json.Linq.JContainer::EnsureParentToken(Newtonsoft.Json.Linq.JToken, System.Boolean, System.Boolean)", QuietGetter, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Boolean Cinemachine.ClipperLib+Int128::op_Equality(Cinemachine.ClipperLib+Int128, Cinemachine.ClipperLib+Int128)", "a box of a structure is never null, so IL2CPP leaves out the tests for that, and their boxes", Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Boolean Cinemachine.ClipperLib+Int128::op_Inequality(Cinemachine.ClipperLib+Int128, Cinemachine.ClipperLib+Int128)", "the code of the == operator is in it, and a box of a structure is never null, so IL2CPP leaves out the tests for that", Windows2022),
		new("System.Boolean System.ArraySegment`1::Equals(System.Object)", "the code of the other Equals is in it, which reads one field through its property here", Android2021),
		new("System.Boolean System.DateTime::IsAmbiguousDaylightSavingTime()", "it shifts the two highest bits of the same number down and compares them with -1", Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Boolean TMPro.TMP_TextUtilities::IntersectLinePlane(TMPro.TMP_TextUtilities+LineSegment, UnityEngine.Vector3, UnityEngine.Vector3, UnityEngine.Vector3&)", "the code of Vector3.Dot is in the caller, and a number times a vector is the same as the vector times the number", Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Boolean UnityEngine.TextCore.Text.FontAsset::IsBitmap()", HasFlag, Android6000, Android6003),
		new("System.Boolean UnityEngine.TextCore.Text.FontAsset::IsColor()", HasFlag, Android6003),
		new("System.Boolean UnityEngine.Timeline.TimelineAsset::DeleteClip(UnityEngine.Timeline.TimelineClip)", SameField, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Boolean UnityEngine.Timeline.TimelineClipExtensions::TryMoveToTrack(UnityEngine.Timeline.TimelineClip, UnityEngine.Timeline.TrackAsset)", SameField, Windows2022),
		new("System.Byte[] System.Security.Cryptography.HashAlgorithm::CaptureHashCodeAndReinitialize()", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Data.DataTable System.Data.DataTable::Clone(System.Data.DataSet)", "CloneTo returns the table that it gets, and the body returns that table itself", Android2022, Android6000, Android6003, Arm2022),
		new("System.Int32 System.Data.DataTableCollection::InternalIndexOf(System.String)", "the code of NamesEqual is in it, and a name without a character is null or empty", Windows2022),
		new("System.Int32 System.Linq.Expressions.Interpreter.AssignLocalBoxedInstruction::Run(System.Linq.Expressions.Interpreter.InterpretedFrame)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Int32 System.Linq.Expressions.Interpreter.StoreLocalBoxedInstruction::Run(System.Linq.Expressions.Interpreter.InterpretedFrame)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Int32 System.Xml.UTF16Decoder::GetChars(System.Byte[], System.Int32, System.Int32, System.Char[], System.Int32)", LittleEndian, Android2022, Android6000, Android6003, Arm2022),
		new("System.Int32 UnityEngine.TextEditingUtilities+KeyEvent::GetHashCode()", "it reads the fields through their properties and subtracts the product with the positive number", Android6003),
		new("System.Net.Security.SslPolicyErrors Mono.Unity.UnityTlsConversions::VerifyResultToPolicyErrror(Mono.Unity.UnityTls+unitytls_x509verify_result)", HasFlag, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.BooleanStorage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.ByteStorage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.CharStorage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.DateTimeStorage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.DoubleStorage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.Int16Storage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.Int32Storage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.Int64Storage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.SByteStorage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.SingleStorage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.UInt16Storage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.UInt32Storage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Data.Common.UInt64Storage::ConvertValue(System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Object System.Runtime.Serialization.Formatters.Binary.IntSizedArray::Clone()", "the code of the copy constructor is in it, which starts like the one without parameters", Windows2022),
		new("System.Reflection.ConstructorInfo System.Type::GetConstructor(System.Reflection.BindingFlags, System.Reflection.Binder, System.Reflection.CallingConventions, System.Type[], System.Reflection.ParameterModifier[])", OtherOperator, Android2022, Android2021, Arm2022),
		new("System.Single UnityEngine.InputSystem.Controls.AxisControl::Preprocess(System.Single)", NegativeNaN, Android2022, Android2021, Arm2022),
		new("System.Single UnityEngine.InputSystem.Processors.InvertProcessor::Process(System.Single, UnityEngine.InputSystem.InputControl)", NegativeNaN, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Single UnityEngine.UI.ScrollRect::RubberDelta(System.Single, System.Single)", NegativeNaN, Arm2022),
		new("System.String Newtonsoft.Json.JsonConvert::SerializeObject(System.Object, Newtonsoft.Json.JsonConverter[])", "the other overload calls the same method with null for the type", Windows2022),
		new("System.Void Cinemachine.CinemachineVirtualCameraBase::OnDestroy()", NullCheckOnly, Windows2022),
		new("System.Void Cinemachine.CinemachineVirtualCameraBase::UpdateVcamPoolStatus()", NullCheckOnly, Windows2022),
		new("System.Void Newtonsoft.Json.Linq.JPropertyKeyedCollection::RemoveItem(System.Int32)", "the item with a number in the collection is that of its list", Windows2022),
		new("System.Void Newtonsoft.Json.Linq.JPropertyKeyedCollection::SetItem(System.Int32, Newtonsoft.Json.Linq.JToken)", "the item with a number in the collection is that of its list", Windows2022),
		new("System.Void Newtonsoft.Json.Utilities.DictionaryWrapper`2::Add(System.Collections.Generic.KeyValuePair`2<!0, !1>)", LateCast, Android2021),
		new("System.Void System.ComponentModel.EventDescriptorCollection::System.Collections.IList.set_Item(System.Int32, System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.BooleanStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.ByteStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.CharStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.DoubleStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.Int16Storage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.Int32Storage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.Int64Storage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.SByteStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.SingleStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.SingleStorage::Set(System.Int32, System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.SqlBinaryStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.SqlBooleanStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.SqlBytesStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android6003, Arm2022),
		new("System.Void System.Data.Common.SqlBytesStorage::Set(System.Int32, System.Object)", LateCast, Windows2022),
		new("System.Void System.Data.Common.SqlCharsStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android6003, Arm2022),
		new("System.Void System.Data.Common.SqlCharsStorage::Set(System.Int32, System.Object)", LateCast, Windows2022),
		new("System.Void System.Data.Common.SqlDecimalStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.SqlGuidStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.SqlUdtStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.StringStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android6003, Arm2022),
		new("System.Void System.Data.Common.TimeSpanStorage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.UInt16Storage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.UInt16Storage::Set(System.Int32, System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.UInt32Storage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.UInt32Storage::Set(System.Int32, System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.UInt64Storage::CopyValue(System.Int32, System.Object, System.Collections.BitArray, System.Int32)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.Common.UInt64Storage::Set(System.Int32, System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Data.DataColumnCollection::OnCollectionChanged(System.ComponentModel.CollectionChangeEventArgs)", UnusedCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.GC::GetMemoryInfo(System.UInt32&, System.UInt64&, System.UInt32&, System.UIntPtr&, System.UIntPtr&)", "UIntPtr.Zero is 0, but the comparison gives static fields random values", Windows2022, Android2022, Android6000, Android6003, Arm2022),
		new("System.Void System.Net.ServicePoint::PutBytes(System.Byte[], System.UInt32, System.Int32)", LittleEndian, Windows2022, Android2022, Android6000, Android6003, Arm2022),
		new("System.Void System.Xml.Schema.Compiler::CleanupAttributeGroup(System.Xml.Schema.XmlSchemaAttributeGroup)", SameField, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Xml.Schema.Compiler::ImportAllCompiledSchemas(System.Xml.Schema.XmlSchemaSet)", "the number of schemas in the set is that of the list which the loop goes through", Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Xml.Schema.Compiler::RecursivelyCheckRedefinedAttributeGroups(System.Xml.Schema.XmlSchemaAttributeGroup, System.Xml.Schema.XmlSchemaAttributeGroup)", SameField, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Xml.Schema.ForwardAxis::.ctor(System.Xml.Schema.DoubleLinkAxis, System.Boolean)", LateCast, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Xml.Schema.KeySequence::set_Item(System.Int32, System.Object)", LateCast, Windows2022, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Xml.Schema.XsdValidator::LoadSchema(System.String, System.String)", "HasSchema looks into the same dictionary", Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("System.Void System.Xml.UTF16Decoder::Convert(System.Byte[], System.Int32, System.Int32, System.Char[], System.Int32, System.Int32, System.Boolean, System.Int32&, System.Int32&, System.Boolean&)", LittleEndian, Android2022, Android6000, Android6003, Arm2022),
		new("System.Void System.Xml.XmlTextReaderImpl::FullAttributeCleanup()", SameField, Windows2022, Android2022, Android2021, Arm2022),
		new("System.Void System.Xml.XmlTextReaderImpl::ResetAttributes()", SameField, Windows2022),
		new("System.Void System.Xml.XmlValidatingReaderImpl::ParseDtdFromParserContext()", "a name without a character is null or empty, and the getters of the arguments only read fields", Arm2022),
		new("System.Void TMPro.TMP_Text::InsertClosingTextStyle(TMPro.TMP_Style, TMPro.TMP_Text+TextProcessingElement[]&, System.Int32&)", LateIndexCheck, Android6000, Android6003),
		new("System.Void TMPro.TMP_Text::InsertOpeningTextStyle(TMPro.TMP_Style, TMPro.TMP_Text+TextProcessingElement[]&, System.Int32&)", LateIndexCheck, Android6000, Android6003),
		new("System.Void UnityEngine.TextCore.Text.TextHandleTemporaryCache::ClearTemporaryCache()", "it clears the list that it has just asked for its count, and the original reads the field with the list once more. Asking for the count changes nothing", Android6000),
		new("System.Void UnityEngine.Timeline.SignalReceiver::RemoveAtIndex(System.Int32)", "the code of Remove is in it, which uses the two lists through their properties here", Windows2022),
		new("System.Void UnityEngine.Timeline.TimelinePlayable+TrackCacheManager::GetTrackAssetsFromRuntimeElements(System.Collections.Generic.IReadOnlyList`1<UnityEngine.Timeline.RuntimeElement>)", SameField, Android6003),
		new("System.Void UnityEngine.UIElements.EventDispatcher::.ctor(System.Collections.Generic.IList`1<UnityEngine.UIElements.IEventDispatchingStrategy>)", "it calls the empty constructor of object before it gives the first fields their values", Windows2022, Android2022, Android2021, Arm2022),
		new("System.Void UnityEngine.UIElements.FocusController::SyncIMGUIFocus(System.Int32, UnityEngine.UIElements.Focusable, System.Boolean)", "it converts null to a number and forgets that, which only runs the static constructor that the next call needs, too", Windows2022),
		new("System.Void UnityEngine.UIElements.ListViewController::Move(System.Int32, System.Int32)", "the code of Mathf.Min and Mathf.Max is in it, and it asks for the list only once", Android2021),
		new("UnityEngine.UIElements.VisualElement UnityEngine.UIElements.VisualElement::GetNextElementDepthFirst()", RandomTrees, Android2022, Android6000, Android2021, Android6003, Arm2022),
		new("UnityEngine.UIElements.VisualElement UnityEngine.UIElements.VisualElement::GetPreviousElementDepthFirst()", RandomTrees, Android2022, Android6000, Android2021, Android6003, Arm2022),
	];
}
