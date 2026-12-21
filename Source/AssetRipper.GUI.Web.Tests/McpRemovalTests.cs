using System.Reflection;

namespace AssetRipper.GUI.Web.Tests;

/// <summary>
/// The fork has no MCP server, but upstream has one, so a merge could bring it back unnoticed.
/// </summary>
internal class McpRemovalTests
{
	[Test]
	public async Task NoMcpLibraryIsADependencyOfTheWebInterface()
	{
		// The runtime's assembly list has every direct and indirect dependency of the web interface.
		string[] assemblies = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator);
		string[] names = assemblies.Select(path => Path.GetFileNameWithoutExtension(path)).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(names).Contains("AssetRipper.GUI.Web");
			await Assert.That(names.Where(name => name.StartsWith("ModelContextProtocol", StringComparison.OrdinalIgnoreCase))).IsEmpty();
		}
	}

	[Test]
	public async Task NoArgumentTurnsOnMcpTools()
	{
		IEnumerable<string> properties = typeof(Arguments).GetProperties(BindingFlags.Instance | BindingFlags.Public).Select(property => property.Name);

		await Assert.That(properties.Where(name => name.Contains("Mcp", StringComparison.OrdinalIgnoreCase))).IsEmpty();
	}
}
