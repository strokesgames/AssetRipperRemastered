using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for writing shader properties.
/// </summary>
internal class ShaderLabPropertyTests
{
	[Test]
	public async Task IntegerPropertyDefaultIsWrittenFromItsBits()
	{
		// Unity stores the default of an Integer property as the bits of the integer in the float field: 6 reads as 8.4E-45.
		IShader shader = AssetCreator.CreateCollection(new UnityVersion(6000, 0, 79)).CreateShader();
		ISerializedProperty property = shader.ParsedForm!.PropInfo.Props.AddNew();
		property.Name = "_Iterations";
		property.Description = "Loop Iterations";
		property.Type = (int)SerializedPropertyType.Int;
		property.DefValue_0_ = BitConverter.Int32BitsToSingle(6);

		await Assert.That(ShaderLabWriter.GetPropertyLine(property)).IsEqualTo("_Iterations (\"Loop Iterations\", Integer) = 6");
	}
}
