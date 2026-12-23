using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The mathematical functions of the static C runtime for x86-64, from the Windows SDKs 10.0.19041 and 10.0.26100, one before them and one
/// in between.
/// </summary>
/// <remarks>
/// Each version has its own code for most functions, and some functions have more than one for different processors. The names come from
/// the symbols of the two libraries. The functions of the other versions are the same except for the places of variables on the stack, the
/// order of some instructions and a few comparisons, and most of them pass their own name to the function that reports errors. No two
/// functions in the list that compute something else have the same code.
/// </remarks>
internal static class MathFingerprints
{
	private static readonly MathFingerprint[] All =
	[
		new(0x540F, 8, "102CE107EEA92C3321A99BD96660159B", new NativeNumberFunction(NumberFunction.Absolute, 64)),
		new(0x8348, 508, "008B0E74792C3BB5097BA5915B142610", new NativeNumberFunction(NumberFunction.ArcCosine, 32)),
		new(0x8348, 540, "2069F1F5BA204448C68EA2A95FEE9A80", new NativeNumberFunction(NumberFunction.ArcCosine, 32)),
		new(0x8348, 556, "934AA3773C0F89163917351AE30C8B00", new NativeNumberFunction(NumberFunction.ArcCosine, 32)),
		new(0x8348, 556, "C0F4DB094539A58922B793C9AB89AF1E", new NativeNumberFunction(NumberFunction.ArcCosine, 32)),
		new(0x8348, 607, "71AE7702589FE1DBE90415B998816906", new NativeNumberFunction(NumberFunction.ArcCosine, 32)),
		new(0x8348, 628, "403683BD3BCA7CDAF66C1C8AC8273850", new NativeNumberFunction(NumberFunction.ArcCosine, 64)),
		new(0x8348, 670, "D9E5DB2AD3FC5AC1B6EC6BFC6EC9EAC3", new NativeNumberFunction(NumberFunction.ArcCosine, 64)),
		new(0x8348, 671, "3C8F422D2A7AC5C63DF08D595551B17A", new NativeNumberFunction(NumberFunction.ArcCosine, 64)),
		new(0x8348, 676, "59619E93687D36DD1F88123920E01CF7", new NativeNumberFunction(NumberFunction.ArcCosine, 64)),
		new(0x8348, 696, "1B014BC329187FB9E98C6FB54C3C2AED", new NativeNumberFunction(NumberFunction.ArcCosine, 64)),
		new(0x8348, 490, "B4038FC3A08F15DCEA037F8CE7F8D820", new NativeNumberFunction(NumberFunction.ArcSine, 32)),
		new(0x8348, 507, "A5D9DCEFD216DB97C8F0F15D8AE928EE", new NativeNumberFunction(NumberFunction.ArcSine, 32)),
		new(0x8348, 555, "AA574C33A138E899873C15A7C60FD584", new NativeNumberFunction(NumberFunction.ArcSine, 32)),
		new(0x8148, 558, "0528C0DCFA0CD63038814AABD9FAAEE2", new NativeNumberFunction(NumberFunction.ArcSine, 32)),
		new(0x8148, 574, "0202F4B92F5CC7FE66DD80A510CCD161", new NativeNumberFunction(NumberFunction.ArcSine, 32)),
		new(0x8348, 621, "4699E8DC544912424FD504BE61EE00D1", new NativeNumberFunction(NumberFunction.ArcSine, 64)),
		new(0x8348, 644, "7FDC6F94A5224055DD0F109B3438D48C", new NativeNumberFunction(NumberFunction.ArcSine, 64)),
		new(0x8348, 650, "1CAF42753A736D6DDCA32A721CD7A3D1", new NativeNumberFunction(NumberFunction.ArcSine, 64)),
		new(0x8348, 664, "40B8B388DEEE72547D8DA40965B2F300", new NativeNumberFunction(NumberFunction.ArcSine, 64)),
		new(0x8148, 668, "E987E848DE65151EFA4206707B9EB2EA", new NativeNumberFunction(NumberFunction.ArcSine, 64)),
		new(0x8148, 686, "BCBE5AA4239B4CBFE3AD12185A8E3795", new NativeNumberFunction(NumberFunction.ArcSine, 64)),
		new(0x8348, 430, "934021E6F7FFEB47A6BF02CC69F5E58D", new NativeNumberFunction(NumberFunction.ArcTangent, 32)),
		new(0x8348, 473, "D61FD1F729E61E08801EEF0181E3ED99", new NativeNumberFunction(NumberFunction.ArcTangent, 32)),
		new(0x8348, 492, "9B9E63C806BBF52D48180F0D8DE050CD", new NativeNumberFunction(NumberFunction.ArcTangent, 32)),
		new(0x8348, 502, "A5634B49AA6EA0C16EFE7C06A6B27446", new NativeNumberFunction(NumberFunction.ArcTangent, 32)),
		new(0x8348, 533, "A2A05C0C1357EA61B94E14CF81D7F42F", new NativeNumberFunction(NumberFunction.ArcTangent, 64)),
		new(0x8348, 534, "16E12EE602DCB1EE8097FCA50F61143A", new NativeNumberFunction(NumberFunction.ArcTangent, 64)),
		new(0x8348, 536, "594731A5CCF2B82D0D8B4FF75A8A2EFB", new NativeNumberFunction(NumberFunction.ArcTangent, 64)),
		new(0x8348, 556, "39F1CCD965C8CD12793786343B394F24", new NativeNumberFunction(NumberFunction.ArcTangent, 64)),
		new(0x8948, 987, "AD058FA65B4B179DB5E69E6F983B3F6F", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 32)),
		new(0x8948, 1008, "FA776A35A9C90DE7CD1E2894AA63F312", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 32)),
		new(0x8948, 1015, "3F7096B750307B9974DD8F26ED34380E", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 32)),
		new(0x8948, 1016, "765A3F5E0DC47B7728F149B6AD9418C6", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 32)),
		new(0x8948, 1018, "F03E34F0441FECA73B270C485D7BA06E", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 32)),
		new(0x8B48, 1045, "DE24C40F4CE5BB3CF6EFA5F3B0333E38", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 32)),
		new(0x8948, 1532, "17972370B9A1BF079705002797BB3D4C", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 64)),
		new(0x8948, 1549, "63CC080781D8A80C6C02BD881BE29152", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 64)),
		new(0x8948, 1623, "80D788BCC91006F1CC0529869E141ACA", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 64)),
		new(0x8B48, 1768, "10952214675150FFBD6CF615993ABE8A", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 64)),
		new(0x8B48, 1793, "F474C92280BEE483143FB5B940E00800", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 64)),
		new(0x8B48, 1820, "EF136B6F1BAF20FAAE9A27382E658E0F", new NativeNumberFunction(NumberFunction.ArcTangentOfPoint, 64)),
		new(0x0F66, 7, "E03862C746E99C53D75E9A8AA2C95265", new NativeNumberFunction(NumberFunction.Ceiling, 32)),
		new(0x3345, 116, "664E715F3A077A8117BF9D33E6A7DE3A", new NativeNumberFunction(NumberFunction.Ceiling, 32)),
		new(0x3345, 135, "1CF9C39F8B5EB13C31F38338E96E88B6", new NativeNumberFunction(NumberFunction.Ceiling, 32)),
		new(0x3345, 141, "D1F1759F5582779F388DFDFED428DF4F", new NativeNumberFunction(NumberFunction.Ceiling, 32)),
		new(0x0F66, 7, "4CCD7AC08335B5F0C4E7DD0798BE405C", new NativeNumberFunction(NumberFunction.Ceiling, 64)),
		new(0x3345, 170, "E3F39FBF7416A5527291DFE1FCE2C767", new NativeNumberFunction(NumberFunction.Ceiling, 64)),
		new(0x3345, 194, "28451EA1AB0671B556DB300E992C7A32", new NativeNumberFunction(NumberFunction.Ceiling, 64)),
		new(0x3D83, 543, "21E2396BD0F6C4039CAA1ED92FF25BFB", new NativeNumberFunction(NumberFunction.Cosine, 32)),
		new(0x8348, 667, "F26DD7FE883E81A79DE9E010D53A3494", new NativeNumberFunction(NumberFunction.Cosine, 32)),
		new(0x8348, 1279, "644D32ADACB4E4E62037075058A4FE8B", new NativeNumberFunction(NumberFunction.Cosine, 32)),
		new(0x8348, 1402, "56C670ACED6718E226110B12876CC0D7", new NativeNumberFunction(NumberFunction.Cosine, 64)),
		new(0x3D83, 346, "D4936548794CC097DABE7901B6C30991", new NativeNumberFunction(NumberFunction.Exponential, 32)),
		new(0x0F66, 362, "59E8036362B3332912720E266032E7D6", new NativeNumberFunction(NumberFunction.Exponential, 32)),
		new(0x8348, 679, "38CE47181C4A8888992A73FA3234410B", new NativeNumberFunction(NumberFunction.Exponential, 32)),
		new(0x8348, 1013, "608FD64E6692853FCA096A3059AEC658", new NativeNumberFunction(NumberFunction.Exponential, 64)),
		new(0x8348, 1045, "53699DA0F2748DD281ADE0192072B054", new NativeNumberFunction(NumberFunction.Exponential, 64)),
		new(0x0F66, 7, "E3CB93BC441F7BF144C3C1100EFFA92D", new NativeNumberFunction(NumberFunction.Floor, 32)),
		new(0x3345, 110, "0EF569285CC5195177DD3A02CCB94FCA", new NativeNumberFunction(NumberFunction.Floor, 32)),
		new(0x3345, 124, "6B62A87FA2584326D4AAFB03BEC3EB10", new NativeNumberFunction(NumberFunction.Floor, 32)),
		new(0x3345, 130, "940E34496A2B836755B45BA269F84E65", new NativeNumberFunction(NumberFunction.Floor, 32)),
		new(0x0F66, 7, "2DC9DE64307E5EB43E7F5440B4A2CC5E", new NativeNumberFunction(NumberFunction.Floor, 64)),
		new(0x3345, 158, "93E18653FFCA99F27EFB5A55D450D752", new NativeNumberFunction(NumberFunction.Floor, 64)),
		new(0x3345, 176, "CE9C3E7D225A14E96E6B50863F245FD9", new NativeNumberFunction(NumberFunction.Floor, 64)),
		new(0x8348, 656, "0D779AAA0EDF984E74F4427B0B7A41BD", new NativeNumberFunction(NumberFunction.HyperbolicCosine, 32)),
		new(0x8148, 768, "846943D403D6A58F3D31DB4FC1791477", new NativeNumberFunction(NumberFunction.HyperbolicCosine, 32)),
		new(0x8348, 787, "650F14D1E1C7E6DE6A77A43B031366F8", new NativeNumberFunction(NumberFunction.HyperbolicCosine, 32)),
		new(0x5340, 880, "317E2D8AE169199E5844E0397217F6A1", new NativeNumberFunction(NumberFunction.HyperbolicCosine, 64)),
		new(0x8348, 881, "812EC9F7AC6333DEFA66100BC0D00C44", new NativeNumberFunction(NumberFunction.HyperbolicCosine, 64)),
		new(0x8148, 961, "752626BF5DE66BBBA32ED7DADED93559", new NativeNumberFunction(NumberFunction.HyperbolicCosine, 64)),
		new(0x8348, 676, "73C7E3FE13F385BFC01737EAA342CB79", new NativeNumberFunction(NumberFunction.HyperbolicSine, 32)),
		new(0x8148, 794, "4EC688D6347FBF4D64A4C5CE23654B1D", new NativeNumberFunction(NumberFunction.HyperbolicSine, 32)),
		new(0x8148, 806, "FD9C7548CE1795B4438409AC58F9D024", new NativeNumberFunction(NumberFunction.HyperbolicSine, 32)),
		new(0x8348, 835, "CC0D83EBFBD034317E83D70CC120533C", new NativeNumberFunction(NumberFunction.HyperbolicSine, 32)),
		new(0x8348, 917, "4743A87E1CB7AA0C1FADCE86C256EC59", new NativeNumberFunction(NumberFunction.HyperbolicSine, 64)),
		new(0x8348, 929, "A03BC1FDAEFA8A6E82065A3F8273892B", new NativeNumberFunction(NumberFunction.HyperbolicSine, 64)),
		new(0x8148, 940, "4DE53C096A5C6B47F19D2818CD1E24A9", new NativeNumberFunction(NumberFunction.HyperbolicSine, 64)),
		new(0x8148, 1038, "1ABA7ADED0FA7405F8EA4CB2F57A7459", new NativeNumberFunction(NumberFunction.HyperbolicSine, 64)),
		new(0x8348, 615, "A8A70139ADC5159536CA60AE439C353C", new NativeNumberFunction(NumberFunction.HyperbolicTangent, 32)),
		new(0x8148, 632, "4342637F87BB1F99E73A919EE84FC07E", new NativeNumberFunction(NumberFunction.HyperbolicTangent, 32)),
		new(0x8B48, 652, "A3D57CAA3026B2809D50F7FE5C311DF0", new NativeNumberFunction(NumberFunction.HyperbolicTangent, 32)),
		new(0x8348, 606, "88BD61CBF5A478F371837B8B84BFA2D2", new NativeNumberFunction(NumberFunction.HyperbolicTangent, 64)),
		new(0x8348, 734, "33F3CA1EB8093BE6AB8E8A281D63E538", new NativeNumberFunction(NumberFunction.HyperbolicTangent, 64)),
		new(0x8348, 786, "D554A56BA73DA79DD768AC7488F363B2", new NativeNumberFunction(NumberFunction.HyperbolicTangent, 64)),
		new(0x0F66, 441, "E48D931705B579E275FBD19B9836BE27", new NativeNumberFunction(NumberFunction.Logarithm, 32)),
		new(0x3D83, 460, "D574E85D1045BAD3D7E1EEE3704901A1", new NativeNumberFunction(NumberFunction.Logarithm, 32)),
		new(0x8348, 1014, "AB4D31B4CFAC674FE4A0EFF51F2EB358", new NativeNumberFunction(NumberFunction.Logarithm, 32)),
		new(0x8348, 1323, "D74314FC3D8A24A96A42A6785DA59CCA", new NativeNumberFunction(NumberFunction.Logarithm, 64)),
		new(0x3D83, 504, "DA06170EE3F768EAE62649616398F1AD", new NativeNumberFunction(NumberFunction.Logarithm10, 32)),
		new(0x0F66, 512, "968547D541AE7A16F1F48B4A9BFE5D9C", new NativeNumberFunction(NumberFunction.Logarithm10, 32)),
		new(0x8348, 1237, "20001C6FDDE6B67FF38BF5BF76D71AE8", new NativeNumberFunction(NumberFunction.Logarithm10, 32)),
		new(0x8348, 1451, "6FCCAE7A1FAFC30293BA2237481441B4", new NativeNumberFunction(NumberFunction.Logarithm10, 64)),
		new(0x8348, 3766, "1CBCB71C199802292D44DE12EDA406B7", new NativeNumberFunction(NumberFunction.Power, 32)),
		new(0x8348, 3782, "77CE581D7A1C7CB2C610F49F86193C77", new NativeNumberFunction(NumberFunction.Power, 32)),
		new(0x8948, 1852, "1880E9502712E438B7091FA9EB7FCB87", new NativeNumberFunction(NumberFunction.Power, 64)),
		new(0x8948, 1872, "49C97C605A76A7F907A73FA588A0E17F", new NativeNumberFunction(NumberFunction.Power, 64)),
		new(0x8948, 2022, "0E2F0AC6C99C1A2C30D6CCA94EEB0321", new NativeNumberFunction(NumberFunction.Power, 64)),
		new(0x8148, 5777, "6C7B33EB89A7E32A88D9FBBA33A009BD", new NativeNumberFunction(NumberFunction.Power, 64)),
		new(0x0FF3, 577, "FF8840E65D16990A7D15C3D0801AE1F6", new NativeNumberFunction(NumberFunction.Remainder, 32)),
		new(0x0FF3, 580, "C328C3E06D17B8A38774142519D2D7DD", new NativeNumberFunction(NumberFunction.Remainder, 32)),
		new(0x0FF3, 587, "86254AC665A89AE94F7BFCF4154D570B", new NativeNumberFunction(NumberFunction.Remainder, 32)),
		new(0x0FF3, 856, "F55CA9C1225E3CA33FC41179B3EC19E8", new NativeNumberFunction(NumberFunction.Remainder, 32)),
		new(0x8148, 692, "6A7E60B35FCF4CECF9CAF44E09EE2D6A", new NativeNumberFunction(NumberFunction.Remainder, 64)),
		new(0x8148, 724, "08CA0F657286D9526B3D664B737A4FA1", new NativeNumberFunction(NumberFunction.Remainder, 64)),
		new(0x8148, 724, "64CC795176B9A8189BC1567E57E1E31A", new NativeNumberFunction(NumberFunction.Remainder, 64)),
		new(0x8148, 724, "6580D74C7B51BE01ABDA7FEABDEC2C44", new NativeNumberFunction(NumberFunction.Remainder, 64)),
		new(0x8B48, 1228, "424B47BB31A5D1AEC762E2BBD9B94CE1", new NativeNumberFunction(NumberFunction.Remainder, 64)),
		new(0x3D83, 845, "1EB711E17DAAC902ACFF5217407CC626", new NativeNumberFunction(NumberFunction.Sine, 32)),
		new(0x8348, 874, "37D001EB29B044F0F235EE77DBA22C6A", new NativeNumberFunction(NumberFunction.Sine, 32)),
		new(0x8348, 1782, "6C8439EFCE6AC3A92C6037578BE5C21E", new NativeNumberFunction(NumberFunction.Sine, 32)),
		new(0x8348, 1782, "C8E626E7F5D6BDDFC4FB3F5D9597DADD", new NativeNumberFunction(NumberFunction.Sine, 32)),
		new(0x8348, 1386, "F198FF66931A2C6669DBAE9D5C2F22B2", new NativeNumberFunction(NumberFunction.Sine, 64)),
		new(0x8348, 155, "77CF6ED733A4A860AC84AB32569F1EBC", new NativeNumberFunction(NumberFunction.SquareRoot, 32)),
		new(0x0FF3, 159, "0533511D66FF8935CC65C97FB98FE28A", new NativeNumberFunction(NumberFunction.SquareRoot, 32)),
		new(0x0FF3, 171, "658D3006FB130D1C1736CC9244F22F96", new NativeNumberFunction(NumberFunction.SquareRoot, 32)),
		new(0x8348, 184, "FBBDA713A8F37113F844912FAA869D43", new NativeNumberFunction(NumberFunction.SquareRoot, 64)),
		new(0x0FF2, 201, "5F20228AFDF6A1B17CF05B83E2C65139", new NativeNumberFunction(NumberFunction.SquareRoot, 64)),
		new(0x0FF2, 201, "D8614EDFD9128F2B8E7C00847C089D51", new NativeNumberFunction(NumberFunction.SquareRoot, 64)),
		new(0x3D83, 730, "CEE3CF5B70F0F5B2EEFB27C2EB3462F6", new NativeNumberFunction(NumberFunction.Tangent, 32)),
		new(0x0F66, 794, "03AB581A98D26FAAA6C6C1F72FE67C6F", new NativeNumberFunction(NumberFunction.Tangent, 32)),
		new(0x8348, 1651, "25AE498BAA4F4A411F8809F99F10EE00", new NativeNumberFunction(NumberFunction.Tangent, 32)),
		new(0x8348, 1651, "B2A97A32E8882CE2864CBB30E136275E", new NativeNumberFunction(NumberFunction.Tangent, 32)),
		new(0x8148, 1459, "2ACD823F4C4171E9F14C55855D11A4D8", new NativeNumberFunction(NumberFunction.Tangent, 64)),
		new(0x8148, 1472, "4DCC566D23238953B3E32881C00C215F", new NativeNumberFunction(NumberFunction.Tangent, 64)),
		new(0x3D83, 18, "FCED680421EF45B115C5FF3D79F64E17", null),
		new(0x058B, 22, "7A30CEB46C0A4410256F7D386D9D5A75", null),
	];

	private static readonly ILookup<ushort, MathFingerprint> ByStart = All.OrderBy(f => f.Length).ToLookup(f => f.Start);

	/// <summary>
	/// The length of the longest function.
	/// </summary>
	public static int MaximumLength { get; } = All.Max(f => f.Length);

	/// <summary>
	/// All functions whose code starts with two bytes, the shortest ones first.
	/// </summary>
	public static IEnumerable<MathFingerprint> Find(ushort start)
	{
		return ByStart[start];
	}
}
