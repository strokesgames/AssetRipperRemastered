using AssetRipper.ShaderDecompiler.Metal.Syntax;

namespace AssetRipper.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for the MSL lexer, preprocessor and parser.
/// </summary>
internal class MslParserTests
{
	[Test]
	public async Task StructMembersKeepTheirAttributes()
	{
		MslProgram program = MslParser.Parse(MetalTranslation.Header + """
			struct Mtl_FragmentIn
			{
			    uint TEXCOORD3 [[ user(TEXCOORD3) ]]  [[ flat ]];
			    float4 mtl_Position [[ position, invariant ]];
			};
			""");

		MslStructDeclaration structDeclaration = program.Declarations.OfType<MslStructDeclaration>().Single();
		MslDeclarator flat = structDeclaration.Members[0].Declarators[0];
		MslDeclarator position = structDeclaration.Members[1].Declarators[0];
		using (Assert.Multiple())
		{
			await Assert.That(flat.Attributes.Select(a => a.ToString())).IsEquivalentTo(["user(TEXCOORD3)", "flat"]);
			await Assert.That(position.Attributes.Select(a => a.Name)).IsEquivalentTo(["position", "invariant"]);
		}
	}

	[Test]
	public async Task ParenthesizedTypesAreCastsAndParenthesizedNamesAreNot()
	{
		MslProgram program = MslParser.Parse(MetalTranslation.Header + """
			uint f(bool b, uint u) { return b ? (uint)0 : (u); }
			""");

		MslFunctionDeclaration function = program.Declarations.OfType<MslFunctionDeclaration>().Single();
		MslReturnStatement statement = (MslReturnStatement)function.Body!.Statements[0];
		MslConditionalExpression conditional = (MslConditionalExpression)statement.Value!;
		using (Assert.Multiple())
		{
			await Assert.That(conditional.WhenTrue).IsTypeOf<MslCastExpression>();
			await Assert.That(conditional.WhenFalse).IsTypeOf<MslIdentifierExpression>();
		}
	}

	[Test]
	public async Task TemplateFunctionsAreParsed()
	{
		MslProgram program = MslParser.Parse(MetalTranslation.Header + """
			template <typename UVecType> UVecType bitFieldInsert(const UVecType width, const UVecType offset, const UVecType src2, const UVecType src3)
			{
				UVecType bitmask = (((UVecType(1) << width)-1) << offset) & 0xffffffff;
				return ((src2 << offset) & bitmask) | (src3 & ~bitmask);
			};
			""");

		MslFunctionDeclaration function = program.Declarations.OfType<MslFunctionDeclaration>().Single();
		using (Assert.Multiple())
		{
			await Assert.That(function.TemplateParameters).IsEquivalentTo(["UVecType"]);
			await Assert.That(function.Parameters.Count).IsEqualTo(4);
			await Assert.That(function.Body!.Statements.Count).IsEqualTo(2);
		}
	}

	[Test]
	public async Task ConstexprSamplersAreDeclarationsWithConstructorArguments()
	{
		MslProgram program = MslParser.Parse(MetalTranslation.Header + """
			void f()
			{
			    constexpr sampler sampler_LinearClamp(filter::linear,mip_filter::nearest,address::clamp_to_edge);
			}
			""");

		MslDeclarationStatement declaration = (MslDeclarationStatement)program.Declarations.OfType<MslFunctionDeclaration>().Single().Body!.Statements[0];
		MslDeclarator declarator = declaration.Declarators[0];
		using (Assert.Multiple())
		{
			await Assert.That(declaration.Qualifiers).Contains("constexpr");
			await Assert.That(declarator.IsConstructorInitializer).IsTrue();
			await Assert.That(((MslCallExpression)declarator.Initializer!).Arguments.OfType<MslIdentifierExpression>().Select(a => a.Name))
				.IsEquivalentTo(["filter::linear", "mip_filter::nearest", "address::clamp_to_edge"]);
		}
	}

	[Test]
	public async Task FunctionLikeMacrosPasteTokens()
	{
		// HLSLcc's framebuffer fetch attribute, chosen by the Metal version.
		List<MslToken> tokens = MslLexer.Tokenize("""
			#if __METAL_VERSION__ >= 230
			    #define COLOR_INPUT(idx) color(rp_input_remap_ ## idx)
			#else
			    #define COLOR_INPUT(idx) position
			#endif
			COLOR_INPUT(0)
			""");

		await Assert.That(string.Join(" ", tokens.Where(t => t.Kind != MslTokenKind.End).Select(t => t.Text))).IsEqualTo("color ( rp_input_remap_0 )");
	}

	[Test]
	public async Task DeclarationsWithConstructorArgumentsAreNotFunctionCalls()
	{
		MslProgram program = MslParser.Parse(MetalTranslation.Header + """
			void f(constant float4& d)
			{
			    rasterization_rate_map_decoder map(*(constant rasterization_rate_map_data*)(&d));
			    map.compute();
			}
			""");

		IReadOnlyList<MslStatement> statements = program.Declarations.OfType<MslFunctionDeclaration>().Single().Body!.Statements;
		using (Assert.Multiple())
		{
			await Assert.That(statements[0]).IsTypeOf<MslDeclarationStatement>();
			await Assert.That(statements[1]).IsTypeOf<MslExpressionStatement>();
		}
	}
}
