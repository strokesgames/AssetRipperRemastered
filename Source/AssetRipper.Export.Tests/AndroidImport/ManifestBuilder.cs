using AssetRipper.Import.Platforms.Android;
using System.Globalization;

namespace AssetRipper.Export.Tests.AndroidImport;

/// <summary>
/// Builds compiled <c>AndroidManifest.xml</c> files for tests.
/// </summary>
internal static class ManifestBuilder
{
	/// <summary>
	/// How <c>android:versionCode</c> is stored.
	/// </summary>
	public enum VersionCodeEncoding
	{
		DecimalInteger,
		HexadecimalInteger,
		String,
		Omitted,
	}

	/// <summary>
	/// Builds a manifest root element with <c>package</c>, <c>android:versionCode</c> and <c>android:versionName</c>.
	/// </summary>
	/// <param name="packageName">The package, or null to leave the attribute out.</param>
	/// <param name="versionCode">The version code.</param>
	/// <param name="versionName">The version name, or null to leave the attribute out.</param>
	/// <param name="utf8">Whether the string pool is UTF-8 rather than UTF-16.</param>
	/// <param name="encoding">How the version code is stored.</param>
	/// <param name="blankAttributeNames">Whether the Android attribute names are empty strings, as shrinking tools leave them.</param>
	/// <param name="writeResourceMap">Whether to write the resource map.</param>
	/// <param name="rootName">The root element name.</param>
	public static byte[] Build(
		string? packageName = "com.example.game",
		int versionCode = 42,
		string? versionName = "1.2.3",
		bool utf8 = false,
		VersionCodeEncoding encoding = VersionCodeEncoding.DecimalInteger,
		bool blankAttributeNames = false,
		bool writeResourceMap = true,
		string rootName = "manifest")
	{
		BinaryXmlBuilder builder = new(utf8);
		builder.WriteResourceMap = writeResourceMap;
		uint versionCodeName = builder.AddAttributeName(blankAttributeNames ? string.Empty : "versionCode", AndroidManifestInfo.VersionCodeResourceId);
		uint versionNameName = builder.AddAttributeName(blankAttributeNames ? string.Empty : "versionName", AndroidManifestInfo.VersionNameResourceId);
		uint prefix = builder.AddString("android");
		uint androidNamespace = builder.AddString(AndroidManifestInfo.AndroidNamespace);
		uint root = builder.AddString(rootName);

		List<BinaryXmlBuilder.AttributeData> attributes = [];
		if (packageName is not null)
		{
			uint package = builder.AddString(packageName);
			attributes.Add(new(BinaryXmlBuilder.NoIndex, builder.AddString("package"), package, AndroidXmlAttribute.TypeString, package));
		}

		switch (encoding)
		{
			case VersionCodeEncoding.DecimalInteger:
				attributes.Add(new(androidNamespace, versionCodeName, BinaryXmlBuilder.NoIndex, AndroidXmlAttribute.TypeIntDecimal, unchecked((uint)versionCode)));
				break;
			case VersionCodeEncoding.HexadecimalInteger:
				attributes.Add(new(androidNamespace, versionCodeName, BinaryXmlBuilder.NoIndex, AndroidXmlAttribute.TypeIntHexadecimal, unchecked((uint)versionCode)));
				break;
			case VersionCodeEncoding.String:
				uint text = builder.AddString(versionCode.ToString(CultureInfo.InvariantCulture));
				attributes.Add(new(androidNamespace, versionCodeName, text, AndroidXmlAttribute.TypeString, text));
				break;
		}

		if (versionName is not null)
		{
			uint value = builder.AddString(versionName);
			attributes.Add(new(androidNamespace, versionNameName, value, AndroidXmlAttribute.TypeString, value));
		}

		return builder.Build(root, attributes, prefix, androidNamespace);
	}
}
