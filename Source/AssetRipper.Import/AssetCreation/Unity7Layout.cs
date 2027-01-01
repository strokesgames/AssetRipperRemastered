using AssetRipper.Assets;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.Structure.Assembly.TypeTrees;
using AssetRipper.IO.Endian;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1931382934;
using AssetRipper.SourceGenerated.Classes.ClassID_215;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_328;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Classes.ClassID_57;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using System.Buffers;
using System.Buffers.Binary;

namespace AssetRipper.Import.AssetCreation;

/// <summary>
/// Reads the objects of Unity 7 players whose layout differs from the newest known one in a few fields.
/// </summary>
/// <remarks>
/// <para>
/// The known layouts end with Unity 6000.7. Against them, the type trees that Unity 7000.0.0a23 stores in asset bundles have:
/// </para>
/// <list type="bullet">
/// <item><c>m_ExtraData</c> at the end of every <c>Binding</c>,</item>
/// <item><c>version</c> at the end of every sub-shader,</item>
/// <item>no <c>m_ResourceType</c> in the bindings of buffers and no <c>resType</c> in the resources of compute shaders,</item>
/// <item><c>m_AssetGUID</c> and <c>m_AssetLocalIdentifierInFile</c> at the end of a compute shader,</item>
/// <item><c>m_GlobalIlluminationMeshLod</c> before the sorting layer of every renderer, and four more fields at the end of a panel renderer,</item>
/// <item><c>m_AutoConfigureConnectedOrientation</c> and <c>m_ConnectedOrientation</c> after the connected anchor of a joint,</item>
/// <item><c>m_ExposureValue</c> before the blend distance of a reflection probe,</item>
/// <item><c>m_TonemapMode</c> before the playback speed of a video player.</item>
/// </list>
/// <para>
/// Read with the known layout, such an object still seems to fit when its last fields are 0, because they count as padding. But
/// everything after the added field is wrong, for example the sprite of a sprite renderer.
/// </para>
/// <para>
/// The data is copied into the known layout: added fields are left out and removed ones become 0. Every field that is used keeps its
/// value. The result only counts when the copy uses the object to its last byte and the known layout reads all of the copy.
/// </para>
/// </remarks>
internal static class Unity7Layout
{
	private const ushort FirstUnity7Version = 7000;

	/// <summary>
	/// The size of <c>m_AssetGUID</c> and <c>m_AssetLocalIdentifierInFile</c>.
	/// </summary>
	private const int ComputeShaderTrailerSize = 16 + sizeof(long);

	/// <summary>
	/// The size of <c>m_GenerateAccessibilityHierarchy</c> and <c>m_TrackScreenSpacePosition</c> with their padding,
	/// <c>m_ScreenSpaceOffsetX</c> and <c>m_ScreenSpaceOffsetY</c>.
	/// </summary>
	private const int PanelRendererTrailerSize = 3 * sizeof(int);

	/// <summary>
	/// Reads <paramref name="assetData"/> with the layout of Unity 7, if its class is one of those with a different layout.
	/// </summary>
	/// <param name="assetInfo">The asset to create.</param>
	/// <param name="assetData">The serialized release data of the asset.</param>
	/// <param name="version">The Unity version of the asset.</param>
	/// <param name="asset">The asset, if this layout read all of its data.</param>
	/// <returns>True if the asset was read exactly.</returns>
	public static bool TryRead(AssetInfo assetInfo, ReadOnlySpan<byte> assetData, UnityVersion version, [NotNullWhen(true)] out IUnityObjectBase? asset)
	{
		asset = null;
		if (version.LessThan(FirstUnity7Version) || !assetInfo.Collection.Flags.IsRelease())
		{
			return false;
		}
		IUnityObjectBase? candidate = AssetFactory.CreateSerialized(assetInfo, version);
		if (candidate is not (IShader or IComputeShader or IRenderer or IPanelRenderer or IJoint or IReflectionProbe or IVideoPlayer)
			|| !TypeTreeNodeStruct.TryMakeFromTpk((ClassIDType)assetInfo.ClassID, version, out TypeTreeNodeStruct releaseRoot, out _))
		{
			return false;
		}

		try
		{
			EndianType endianType = assetInfo.Collection.EndianType;
			Copier copier = new(assetData, endianType);
			copier.Copy(releaseRoot);
			copier.Skip(GetTrailerSize(candidate));
			if (!copier.IsAtEnd)
			{
				return false;
			}

			EndianSpanReader reader = new(copier.Result, endianType);
			candidate.Read(ref reader);
			if (reader.Position != reader.Length)
			{
				return false;
			}
			asset = candidate;
			return true;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// Data with another layout usually runs past its end. The default handling reports the object.
			return false;
		}
	}

	/// <summary>
	/// The size of the fields that Unity 7 added at the end of an object.
	/// </summary>
	private static int GetTrailerSize(IUnityObjectBase asset)
	{
		return asset switch
		{
			IComputeShader => ComputeShaderTrailerSize,
			IPanelRenderer => PanelRendererTrailerSize,
			_ => 0,
		};
	}

	/// <summary>
	/// Copies an object from the Unity 7 layout to the known one, field by field.
	/// </summary>
	private ref struct Copier(ReadOnlySpan<byte> source, EndianType endianType)
	{
		/// <summary>
		/// The size of an added or removed number, with its padding if it is a smaller one.
		/// </summary>
		private const int FieldSize = sizeof(int);

		/// <summary>
		/// The size of a boolean with its padding and a quaternion.
		/// </summary>
		private const int JointOrientationSize = 5 * sizeof(int);

		private static ReadOnlySpan<byte> Zeros => [0, 0, 0, 0];

		private readonly ReadOnlySpan<byte> source = source;
		private readonly ArrayBufferWriter<byte> target = new(source.Length + 0x100);
		private int position;

		public readonly bool IsAtEnd => position == source.Length;

		public readonly ReadOnlySpan<byte> Result => target.WrittenSpan;

		public void Copy(TypeTreeNodeStruct node)
		{
			if (node.IsArray)
			{
				CopyArray(node[1]);
			}
			else if (node.Count == 0)
			{
				CopyBytes(GetSize(node.TypeName));
			}
			else
			{
				for (int i = 0; i < node.Count; i++)
				{
					if (i > 0)
					{
						Skip(GetSizeAddedBetween(node[i - 1].Name, node[i].Name));
					}
					if (IsRemovedField(node.TypeName, node[i].Name))
					{
						Write(Zeros);
					}
					else
					{
						Copy(node[i]);
					}
				}
				if (HasAddedField(node.TypeName))
				{
					Skip(FieldSize);
				}
			}
			if (node.AlignBytes)
			{
				Skip(GetPadding(position));
				Write(Zeros[..GetPadding(target.WrittenCount)]);
			}
		}

		public void Skip(int count)
		{
			_ = source.Slice(position, count);
			position += count;
		}

		private void CopyArray(TypeTreeNodeStruct element)
		{
			ReadOnlySpan<byte> countBytes = source.Slice(position, sizeof(int));
			int count = endianType == EndianType.BigEndian ? BinaryPrimitives.ReadInt32BigEndian(countBytes) : BinaryPrimitives.ReadInt32LittleEndian(countBytes);
			CopyBytes(sizeof(int));
			if (element.Count == 0)
			{
				CopyBytes(count * GetSize(element.TypeName));
				return;
			}
			for (int i = 0; i < count; i++)
			{
				Copy(element);
			}
		}

		private void CopyBytes(int count)
		{
			Write(source.Slice(position, count));
			position += count;
		}

		private readonly void Write(ReadOnlySpan<byte> bytes)
		{
			target.Write(bytes);
		}

		private static int GetPadding(int position)
		{
			return -position & 3;
		}

		private static bool HasAddedField(string typeName)
		{
			return typeName is "Binding" or "SerializedSubShader";
		}

		/// <summary>
		/// The size of the fields that Unity 7 added between two known fields.
		/// </summary>
		private static int GetSizeAddedBetween(string previousFieldName, string fieldName)
		{
			return (previousFieldName, fieldName) switch
			{
				("m_LightProbeVolumeOverride", "m_SortingLayerID") => FieldSize,
				("m_IntensityMultiplier", "m_BlendDistance") => FieldSize,
				("m_TimeUpdateMode", "m_PlaybackSpeed") => FieldSize,
				("m_ConnectedAnchor", "m_UseSpring" or "m_Spring" or "m_SwingAxis" or "m_SecondaryAxis") => JointOrientationSize,
				("m_ConnectedArticulationBody", "m_BreakForce") => JointOrientationSize,
				_ => 0,
			};
		}

		private static bool IsRemovedField(string typeName, string fieldName)
		{
			return (typeName, fieldName) is ("BufferBindingParameter", "m_ResourceType") or ("ComputeShaderResource", "resType");
		}

		private static int GetSize(string typeName)
		{
			return typeName switch
			{
				"bool" or "char" or "SInt8" or "UInt8" => 1,
				"short" or "SInt16" or "UInt16" or "unsigned short" => 2,
				"int" or "SInt32" or "UInt32" or "unsigned int" or "float" => 4,
				"SInt64" or "UInt64" or "long long" or "unsigned long long" or "double" or "FileSize" => 8,
				_ => throw new NotSupportedException($"The size of type '{typeName}' is not known."),
			};
		}
	}
}
