using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Tests <see cref="EditorTypes"/> on the folder of a made-up editor.
/// </summary>
internal class EditorTypesTests
{
	private readonly string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(EditorTypesTests)}_{Guid.NewGuid():N}");

	[After(Test)]
	public void DeleteFolder()
	{
		if (Directory.Exists(folder))
		{
			Directory.Delete(folder, true);
		}
	}

	[Test]
	[Arguments("2022.3.62f3", "UnityReferenceAssemblies/unity-4.8-api")]
	[Arguments("2020.3.48f1", "MonoBleedingEdge/lib/mono/4.7.1-api")]
	public async Task TypesAreFoundInTheEngineAndInTheClassLibrary(string version, string classLibrary)
	{
		string package = Path.Combine(folder, "Resources", "PackageManager", "BuiltInPackages", "com.unity.modules.physics");
		Directory.CreateDirectory(package);
		await File.WriteAllTextAsync(Path.Combine(package, "package.json"), "{}");
		await Compile("Managed/UnityEngine", "UnityEngine.CoreModule", "namespace UnityEngine { public class Thing<T> { public void Stripped() { } public class Part { } } internal class Hidden { } internal class Rigidbody { } }");
		await Compile("Managed/UnityEngine", "UnityEngine.PhysicsModule", "namespace UnityEngine { public class Rigidbody { } } namespace UnityEngine.Contacts { public class Contact<T> { } }");
		await Compile("Managed/UnityEngine", "UnityEditor.CoreModule", "namespace UnityEditor { public class Window { } }");
		await Compile(classLibrary, "System.Core", "namespace System.Text { public class Seen { } }");
		await Compile(classLibrary, "Mono.Security", "namespace Mono.Security.X509 { public class Certificate { } }");
		using EditorTypes types = Open(version);

		using (Assert.Multiple())
		{
			await Assert.That(types.Find(new FullTypeName("UnityEngine.Thing`1"))!.Methods.Select(method => method.Name)).Contains("Stripped");
			await Assert.That(types.Find(new FullTypeName("UnityEngine.Thing`1+Part"))).IsNotNull();
			await Assert.That(types.Find(new FullTypeName("UnityEngine.Hidden"))).IsNotNull().Because("a library of a package can see some of them");
			await Assert.That(types.Find(new FullTypeName("UnityEngine.Rigidbody"))!.ParentModule!.AssemblyName).IsEqualTo("UnityEngine.PhysicsModule").Because("a public type comes first");
			await Assert.That(types.FindHiddenLibrary("UnityEngine.Hidden")).IsNull();
			await Assert.That(types.Find(new FullTypeName("Mono.Security.X509.Certificate"))).IsNotNull();
			await Assert.That(types.FindHiddenLibrary("Mono.Security.X509")).IsEqualTo("Mono.Security");
			await Assert.That(types.FindHiddenLibrary("Mono.Security.X509.Certificate")).IsEqualTo("Mono.Security");
			await Assert.That(types.FindHiddenLibrary("UnityEngine.Rigidbody")).IsEqualTo("UnityEngine.PhysicsModule");
			await Assert.That(types.FindHiddenLibrary("UnityEngine.Contacts.Contact")).IsEqualTo("UnityEngine.PhysicsModule");
			foreach (string seen in (string[])["System.Text.Seen", "UnityEngine", "UnityEngine.Thing", "UnityEditor.Window"])
			{
				await Assert.That(types.FindHiddenLibrary(seen)).IsNull().Because(seen);
			}
		}
	}

	/// <summary>
	/// Editors before 2021.2 have System.Drawing, but do not give it to scripts. In Unity 7, scripts see the whole class library.
	/// </summary>
	[Test]
	[Arguments("2022.3.62f3", "UnityReferenceAssemblies/unity-4.8-api", null)]
	[Arguments("2020.3.48f1", "MonoBleedingEdge/lib/mono/4.7.1-api", "System.Drawing")]
	[Arguments("7000.0.0a23", "DotNetSdk/packs/Microsoft.NETCore.App.Ref/10.0.1/ref/net10.0", null)]
	public async Task OldEditorsGiveFewerLibrariesToScripts(string version, string classLibrary, string? expected)
	{
		await Compile(classLibrary, "System.Drawing", "namespace System.Drawing { public class Bitmap { } }");
		await Compile(classLibrary, "System.Xml", "namespace System.Xml { public class XmlNode { } }");
		using EditorTypes types = Open(version);

		using (Assert.Multiple())
		{
			await Assert.That(types.Find(new FullTypeName("System.Drawing.Bitmap"))).IsNotNull();
			await Assert.That(types.FindHiddenLibrary("System.Drawing.Bitmap")).IsEqualTo(expected);
			await Assert.That(types.FindHiddenLibrary("System.Xml.XmlNode")).IsNull();
		}
	}

	[Test]
	public async Task AFolderWithoutAnEditorHasNoTypes()
	{
		using EditorTypes types = Open("2022.3.62f3");

		await Assert.That(types.Find(new FullTypeName("UnityEngine.Object"))).IsNull();
		await Assert.That(types.FindHiddenLibrary("Mono.Security")).IsNull();
	}

	private EditorTypes Open(string version)
	{
		return new EditorTypes(new EditorReferences(new UnityEditorInstallation(version, folder, "", folder)));
	}

	private async Task Compile(string path, string name, string source)
	{
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		await Assert.That(await SourceCompiler.Compile(source, [Path.Combine(runtime, "System.Private.CoreLib.dll")], Path.Combine(folder, path), name)).IsEmpty();
	}
}
