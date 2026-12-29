// Made by tools/make_code_table.py; change tools/code_table.txt instead.
using Nescafe;
using System;
using System.Collections.Generic;

namespace Smb2Godot;

/// <summary>Where routines of the game are in the loaded ROM.</summary>
public sealed class Smb2Code
{
    private static readonly (string Name, int Offset, int Base, string Pattern)[] Routines =
    {
        ("InitArea", 0x04144, 0x8000, "ADC004E93029F08505ADBE04"),
        ("SpawnColumn", 0x04264, 0x8000, "A46EADC0041879????29F08505"),
        ("SpawnRows", 0x042ED, 0x8000, "A5102901A8C8A5D8F0052903"),
        ("SpawnRow", 0x04311, 0x8000, "A2008600E406F00CA500A81871CC8500E84C????A400B1CC8501A2FF88C8C8E8E8E4019003A61260B1CC30F1C8B1CC880A"),
        ("CreateLevelObject", 0x042D2, 0x8000, "8612A5059529A5069515C8B1CC"),
        ("ObjectStart", 0x041E7, 0x8000, "20????20????20????A612CA"),
        ("ObjectsDone", 0x041F5, 0x8000, "ADB904F01338E94720????????"),
        ("ClipSprites", 0x04894, 0x8000, "A90085EEB565A0012904D019"),
        ("DespawnCheck", 0x04964, 0x8000, "ADC004E9308501ADBE04E900"),
        ("Despawn", 0x0499C, 0x8000, "B490B9????2908D013B5A8D00F"),
        ("FindPlayerSide", 0x05E3B, 0x8000, "A528F529850FA514A000F515"),
        ("BeezoDive", 0x044CD, 0x8000, "A51E1004A000F00AA53238E5CB"),
        ("AlbatossSwarm", 0x04B74, 0x8000, "8401A90A959020????ADAE05"),
        ("AlbatossStart", 0x0523B, 0x8000, "6020????F69FB5B1D02CB55B"),
        ("HealthBar", 0x07E55, 0x8000, "A930850020????ADC204F006"),
        ("HealthBarDone", 0x07E94, 0x8000, "ADC404F016CEC4044A2901A8"),
        ("AreaRoutine", 0x04010, 0x8000, "AD2706F00160ADAE04F0034C????"),
        ("AfterPlayerWide", 0x1F13A, 0xC000, "20????20????20????20????A901"),
        ("AfterPlayerTall", 0x1F19D, 0xC000, "A90020????20????20????20????4C????AD2706"),
        ("AfterPlayerSub", 0x1F115, 0xC000, "20????20????4C????20????ADC704"),
        ("FrameCommon", 0x1F146, 0xC000, "A90120????20????20????20????20????"),
        ("CameraSpeed", 0x1F2D2, 0xC000, "85BA6000000000FBFB00FBFB"),
        ("AreaEdges", 0x01316, 0x8000, "A5ECF00DAD2804A46EC001F005"),
        ("AreaEdgeHit", 0x0132C, 0x8000, "A55A19????855AA200A46EA53C"),
        ("PlayerStateRoutine", 0x00A02, 0x8000, "A550C902B01EA900A010CCC204"),
        ("DrawPlayer", 0x1F31A, 0xC000, "AC5000C008F016ACE004D011"),
        ("PitCheck", 0x1F24D, 0xC000, "A90085824C????A51E103FADEE04"),
        ("KillPlayer", 0x1F714, 0xC000, "A9078550A9008DC2048DCA04"),
        ("DeathSound", 0x1F749, 0xC000, "A9088D0306A9808D010660AC3105"),
        ("LoseLife", 0x00A77, 0x8000, "A90285C7A001CEED04D001C8"),
        ("AfterLosingLife", 0x00A83, 0x8000, "8CEC0460A582D036AE2D04B4A8"),
        ("CollisionLoop", 0x0763B, 0x8000, "86ED8AD021ADC7040D1B04D006"),
        ("CollisionNext", 0x076F0, 0x8000, "CA30034C????A612608AD00B"),
        ("AreaReset", 0x1F6DA, 0xC000, "A9008DAE048DAF048DB7048DB304"),
        ("HideSprites", 0x1ECA0, 0xC000, "A000A9F899000288888888D0F7"),
        ("SwitchBank", 0x1FF85, 0xC000, "8DF2060A48A9868D????688D????"),
        ("CopyStats", 0x14451, 0x8000, "A68FBC????A200B9????9D4605"),
        ("LevelCard", 0x1E228, 0xC000, "20????20????A9FF85FD20????"),
        ("StartLevel", 0x1E43B, 0xC000, "20????A9B005C9A4ECD00429FE05C885FF"),
        ("EndOfLevel", 0x1E7A0, 0xC000, "A9808D0306A68FFE2D06AD3105"),
        ("CharacterMenu", 0x1E288, 0xC000, "20????A9008D012020????20????"),
        ("CharacterArrow", 0x1E311, 0xC000, "A000A9218D0103A9C98D0203"),
        ("CharacterIdle", 0x1E2E8, 0xC000, "A5F52903D0034C????A5F52901"),
        ("CharacterChosen", 0x1E3AE, 0xC000, "A9048D0206AE3506AC310520????"),
        ("ContinueGame", 0x1E414, 0xC000, "A9038DED04AE3506BC????8C3105"),
        ("GameOver", 0x1E6C1, 0xC000, "8CF606A9108D030620????20????"),
        ("AreaStart", 0x0401E, 0x8000, "EEAE048DBA058DC4048DC604"),
        ("TallLoop", 0x1E4CC, 0xC000, "20????A90020????20????20????A513F0EEA900851320????20????A5D82904D006"),
        ("PlayerAcross", 0x00A59, 0x8000, "851460A582D026AD2A04C902"),
        ("ObjectAcross", 0x05E9A, 0x8000, "A4ECF0084601B51565029515"),
        ("ObjectAcrossHi", 0x05E9E, 0x8000, "4601B51565029515A61260B53D"),
        ("ObjectMoved", 0x05EA6, 0x8000, "A61260B53D49FF186901953D"),
        ("PlayerTile", 0x01275, 0x8000, "A5ECD00485028503B9????1002C60118753229F0850685E6B51E65018501850420????9004A900F00720????A4E7B101850068AA60850F"),
        ("PlayerTileY", 0x0127D, 0x8000, "B9????1002C60118753229F0850685E6B51E65018501850420????9004A900F00720????A4E7B101850068AA60850F"),
        ("ObjectTile", 0x07BAD, 0x8000, "A5ECD00485028503B9????1002C60118753229F0850685E6B51E65018501850420????9004A900F00720????A4E7B101850068AA6048"),
        ("ObjectTileY", 0x07BB5, 0x8000, "B9????1002C60118753229F0850685E6B51E65018501850420????9004A900F00720????A4E7B101850068AA6048"),
        ("TilePage0", 0x012D1, 0x8000, "85E8A502D9????B005A501D9????600A010BA6D8"),
        ("TilePage3", 0x07C3E, 0x8000, "85E8A502D9????B005A501D9????600A010B48"),
        ("TileAddress0", 0x03A53, 0x8000, "A5E61865E585E76000F0E0D0C0B0A0908070006060616263646566676807BD????8501BD????850260A901"),
        ("TileAddress3", 0x07D2E, 0x8000, "A5E61865E585E76000F0E0D0C0B0A0908070006060616263646566676807BD????8501BD????8502608000"),
        ("ReplaceAcross0", 0x01361, 0x8000, "F00269008502B53318690829F085E6B51F6900850120????68B0D2"),
        ("ReplaceAcross3", 0x07C62, 0x8000, "F00269008502B53318690829F085E6B51F6900850120????68B0A1"),
        ("ReplaceStore0", 0x01385, 0x8000, "910148AE0003A9009D01039829F00A3E01030A3E01039D020398290F0A7D02039D02031869209D0703A5EC0AA8A5012910D001C8B9????187D01039D01039D0603A9029D03039D0803684829C00A2A2AA8B9????8500B9????8501680A0AA8B1009D0403C8B1009D0503C8B1009D0903C8B1009D0A03A9009D0B038A18690A8D0003A6036020282024AD2806D014A5148D0F05A5288D1105A51E8D1005A5328D120560AD0F05"),
        ("ReplaceStore3", 0x07C86, 0x8000, "910148AE0003A9009D01039829F00A3E01030A3E01039D020398290F0A7D02039D02031869209D0703A5EC0AA8A5012910D001C8B9????187D01039D01039D0603A9029D03039D0803684829C00A2A2AA8B9????8500B9????8501680A0AA8B1009D0403C8B1009D0503C8B1009D0903C8B1009D0A03A9009D0B038A18690A8D0003A6036020282024AD2806D014A5148D0F05A5288D1105A51E8D1005A5328D120560A6E8"),
        ("HitboxA", 0x0761A, 0x8000, "A5ECD0028501B93C71850BA900"),
        ("HitboxAHeight", 0x07620, 0x8000, "B93C71850BA9008500B91471"),
        ("HitboxB", 0x076C1, 0x8000, "A5ECD0028502B93C71850CA900"),
        ("HitboxBHeight", 0x076C7, 0x8000, "B93C71850CA9008500B91471"),
        ("HitWrap", 0x07DD4, 0x8000, "20????4C????20????B00D48"),
        ("HitNoWrap", 0x07DDA, 0x8000, "20????B00D48984AAA689D2604"),
        ("Explode", 0x0467F, 0x8000, "C90BB0C6B53379????29F0850E"),
        ("ExplodeExit", 0x04649, 0x8000, "60FB0815FB0815FB0815FF00"),
        ("SnapObject", 0x056BC, 0x8000, "F016A900953DB529690829F0"),
        ("SnapPlayer0", 0x01150, 0x8000, "F002E6146024F55023A52818"),
        ("SnapPlayer3", 0x07D66, 0x8000, "F002E61460850F9830110A0A"),
        ("CharacterWait", 0x1E3A2, 0xC000, "20????A5F52980D0034C????"),
        ("CharacterLoop", 0x1E3A5, 0xC000, "A5F52980D0034C????A9048D0206"),
        ("FirstLives", 0x1E416, 0xC000, "8DED04AE3506BC????8C3105"),
        ("DyingBelow", 0x00A63, 0x8000, "C902F01020????A5463004C939"),
        ("VerticalScroll", 0x1F494, 0xC000, "A6D8D02AA550C902B024AD2B04AC2A04300AD00EC9B4B00AC921B008A499D004F001E8E8AD25048E2504D00286D860850F"),
        ("ScrollStops", 0x0019C, 0x8000, "A90085D86001A5FC8D0905A5"),
        ("FlickerSlot", 0x1F0E9, 0xC000, "CE00041005A9088D0004600104"),
        ("CardWait", 0x1E269, 0xC000, "20????C60210F920????20????"),
        ("ChosenWait1", 0x1E3D6, 0xC000, "20????C61010F9A03FB9????"),
        ("ChosenWait2", 0x1E3EC, 0xC000, "20????C61010F9A9808D0306"),
        ("BonusChance", 0x1E7B7, 0xC000, "20????20????20????20????A90520????20????A917"),
        ("NextLevel", 0x1E802, 0xC000, "AC3506B9????38E901CD3105"),
        ("SkyFlash", 0x07E0B, 0x8000, "ADC604F045CEC604AE0003A93F"),
        ("QuakeOffset", 0x07EA9, 0x8000, "8DC5044C????60FFFFFFFFFF"),
        ("Hurt", 0x079FA, 0x8000, "A585D033ADC20438E910902C"),
        ("WorldStart", 0x1E419, 0xC000, "AE3506BC????8C31058CE704"),
        ("ChooseForLevel", 0x1E425, 0xC000, "20????20????20????A9FF8D4505"),
        ("Ending", 0x1E956, 0xC000, "20????A9808D80400A8D0706"),
        ("WarpZone", 0x1E75D, 0xC000, "AC35068C0504B9????8D3506"),
        ("RunLimit", 0x00DE0, 0x8000, "B9570524F750054A18795705"),
        ("RunLimited", 0x00E05, 0x8000, "24F55038A59CF034A000AE2D04"),
        ("?CopyLevel", 0x1F754, 0xC000, "AC3105B9????186D3205A8B9????"),
        ("?CopyJar", 0x1F7BE, 0xC000, "AC3105B9????186904A8B9????"),
        ("?CopyEnemies", 0x1F77D, 0xC000, "AC3105B9????8501B9????8500"),
        ("?LevelCopied", 0x1E45C, 0xC000, "A90320????20????20????20????20????20????A9B0"),
        ("?LevelLoaded", 0x1E464, 0xC000, "20????20????20????20????A9B0"),
        ("?JarCopied", 0x1E5BF, 0xC000, "A90320????20????A9048D0006"),
        ("?JarLoaded", 0x1E5C7, 0xC000, "A9048D0006A9018D45054C????"),
        ("?AttemptOver", 0x1E6BB, 0xC000, "88F0034C????8CF606A9108D0306"),
        ("?Climbing", 0x00AD1, 0x8000, "A5F7290C4A4AA8C002D00320????"),
        ("?ShellWall", 0x058A4, 0x8000, "F008A9208D02064C????B55B"),
        ("?ShellSlide", 0x058AE, 0x8000, "B55B2904F00320????20????"),
        ("?BetStart", 0x1E864, 0xC000, "CE2B0620????20????A9018529"),
        ("?BetWon", 0x1E8CA, 0xC000, "98186DED049002A9FF8DED04"),
        ("?WaitFrame", 0x1EAAB, 0xC000, "A5110AAABD????85F0BD????85F1A90085EBA5EB10FC60A5F5"),
        ("?BetShown", 0x1E8DB, 0xC000, "8DC806A9208D0306A9A08506"),
        ("?HeartFill", 0x1F21E, 0xC000, "8DC204601F2F3F0020????28"),
        ("?HeartPickup", 0x07807, 0x8000, "901F4C????C917D005ACBC05"),
        ("?HeartDrawn", 0x07E6F, 0x8000, "990102A910990302A901990202"),
        ("?EnemyGone", 0x04539, 0x8000, "B590C91BF030EEAD04ACAD04"),
        ("?SubspaceMushroom", 0x0D496, 0x8000, "B9FB04D005A60720????A941"),
        ("?MushroomTaken", 0x0509A, 0x8000, "A679FEFB04A612EEC30420????"),
        ("?RenderSprite", 0x05B1B, 0x8000, "B490B9????C9FFF01CC01DD003"),
        ("?RenderPlain", 0x05BA7, 0x8000, "B490C038D0034C????B9????"),
        ("?MouserMove", 0x065A5, 0x8000, "A510293FD004A9209586B486"),
        ("?MouserPhysics", 0x065C9, 0x8000, "943D4C????C010D02220????"),
        ("?SpitSlot", 0x055E5, 0x8000, "20????4C????20????3016B46F"),
        ("?SetAttributes", 0x04441, 0x8000, "B490B9????297F9565B9????9D6E04B9????9D8904B9????9D920460A900"),
        ("?ChooseStart", 0x1E425, 0xC000, "20????20????20????A9FF8D4505"),
        ("?ChooseEnd", 0x1E428, 0xC000, "20????20????A9FF8D4505D006"),
        ("?AttemptEnds", 0x1E668, 0xC000, "ACEC04A9008DEC048DE0048D2C06"),
        ("?WalkFaster", 0x00C83, 0x8000, "A53C1879????853CA9008DCA04"),
        ("?WalkedFaster", 0x00C8B, 0x8000, "A9008DCA04F00320????20????"),
        ("?WalkSlower", 0x00D37, 0x8000, "A53C29800A2AA8A53C79????"),
        ("?WalkedSlower", 0x00D4D, 0x8000, "A59AD010A5C7C909F00AA902"),
        ("?FloatStart", 0x00CCD, 0x8000, "AD53058DC904A9008DCA0460"),
        ("?ThrowSpeed", 0x00E99, 0x8000, "953DA9019D2F044A95A860A20A"),
        ("?BlockLands", 0x0570D, 0x8000, "20????B57920????4C????60"),
        ("SubspaceMade", 0x0D478, 0x8000, "6084088607A215DD????F021"),
        ("SubspaceTile", 0x0D479, 0x8000, "84088607A215DD????F021CA"),
        ("?PlacedAtStart", 0x014DC, 0x8000, "A901859D20????4A4A4A4A85E5"),
        ("?SoundFrame", 0x1EC7C, 0xC000, "A90220????20????ADF2064C????"),
        ("?MusicFrame", 0x08361, 0x8000, "AD030630F8C904F013AD0306"),
        ("?PlayerLook", 0x0124F, 0x8000, "8A48A90085008501B9????1002C60018752829F08505084A4A4A4A85E528B514650085028503A5ECD00485028503B9????1002C60118753229F0850685E6B51E65018501850420????9004A900F00720????A4E7B101850068AA60850F"),
        ("?PlayerFound", 0x012A5, 0x8000, "850068AA60850F9830110A0A"),
        ("?ObjectLook", 0x07B87, 0x8000, "8A48A90085008501B9????1002C60018752829F08505084A4A4A4A85E528B514650085028503A5ECD00485028503B9????1002C60118753229F0850685E6B51E65018501850420????9004A900F00720????A4E7B101850068AA6048"),
        ("?ObjectFound", 0x07BDD, 0x8000, "850068AA604829C00A2A2A79????"),
        ("?MovePlayer", 0x00EFA, 0x8000, "A900855A8D24068507850A850E"),
        ("?EnemyTouch", 0x07761, 0x8000, "A4128AF07FB95C041D5B04D0F2"),
        ("?KillEnemy", 0x07866, 0x8000, "20????B9????953DA9E09547B55B"),
        ("?ReplaceTile", 0x0137C, 0x8000, "86034820????68A4E7910148AE0003A9009D01039829F00A3E01030A3E01039D020398290F0A7D02039D02031869209D0703A5EC0AA8A5012910D001C8B9????187D01039D01039D0603A9029D03039D0803684829C00A2A2AA8B9????8500B9????8501680A0AA8B1009D0403C8B1009D0503C8B1009D0903C8B1009D0A03A9009D0B038A18690A8D0003A6036020282024AD2806D014A5148D0F05A5288D1105A51E8D1005A5328D120560AD0F05"),
        ("?AfterWart", 0x02491, 0x8000, "20????E61020????20????20????"),
        ("?InitEnemy", 0x043B0, 0x8000, "20????5D845D845D845D845D"),
        ("?Sound24FE", 0x024FE, 0x8000, "8D04064C????20????20????"),
        ("?Sound4DFF", 0x04DFF, 0x8000, "8D0206EEB404A5EFD057B590"),
        ("?Sound511A", 0x0511A, 0x8000, "8D01064A9D2F0460C940B00B"),
        ("?Sound5192", 0x05192, 0x8000, "8D010620????20????3027A400"),
        ("?Sound53A5", 0x053A5, 0x8000, "8D0506CEBC05A9009DCC04953D"),
        ("?Sound5999", 0x05999, 0x8000, "8D0206D0038D0106C012D008"),
        ("?Sound599E", 0x0599E, 0x8000, "8D0106C012D008BD2F04D003"),
        ("?Sound68AC", 0x068AC, 0x8000, "8D0206A400A920999000997900"),
        ("?Sound69E6", 0x069E6, 0x8000, "8D0106B579D533B00A9533A900"),
        ("?Sound7097", 0x07097, 0x8000, "8D020660A9039D6E04A9008DFE71"),
        ("?Sound722D", 0x0722D, 0x8000, "8D0206BD80042903A8B586A600"),
        ("?Sound7A2E", 0x07A2E, 0x8000, "8D0106608A48A612B590C90F"),
        ("?Sound1E2FB", 0x1E2FB, 0xC000, "8D0206A5F52902F007E68FA904"),
        ("?Sound1E308", 0x1E308, 0xC000, "8D0206A58F2903858FA000A921"),
        ("?Sound1E3B0", 0x1E3B0, 0xC000, "8D0206AE3506AC310520????"),
        ("?Sound1E881", 0x1E881, 0xC000, "8D040620????20????20????"),
        ("?Sound1EAD8", 0x1EAD8, 0xC000, "8D020660A202B529F010D62C"),
    };

    private readonly Dictionary<string, (int Offset, ushort Address)> _found = new();

    /// <summary>Whether every routine was found, apart from those for extras, so the hooks are safe to use.</summary>
    public bool Complete { get; } = true;

    public Smb2Code(Cartridge cartridge)
    {
        var prg = new byte[cartridge.PrgRomBanks * 0x4000];

        for (var i = 0; i < prg.Length; i++)
        {
            prg[i] = cartridge.ReadPrgRom(i);
        }

        foreach (var (name, expected, start, pattern) in Routines)
        {
            var offset = Matches(prg, expected, pattern) ? expected : Search(prg, pattern);

            if (offset < 0)
            {
                Complete &= name[0] == '?';
                Godot.GD.Print("This version of the game has no " + name);
                continue;
            }

            _found[name.TrimStart('?')] = (offset, (ushort)(start | (offset & 0x3FFF)));
        }
    }

    /// <summary>Whether these routines were found, for extras that need them.</summary>
    public bool Has(params string[] names) => Array.TrueForAll(names, _found.ContainsKey);

    /// <summary>Position in the program ROM, which is what hooks go by.</summary>
    public int Offset(string name) => _found[name].Offset;

    /// <summary>Address while the right bank is in place.</summary>
    public ushort Address(string name) => _found[name].Address;

    private static int Search(byte[] prg, string pattern)
    {
        var found = -1;

        for (var i = 0; i < prg.Length; i++)
        {
            if (Matches(prg, i, pattern))
            {
                if (found >= 0)
                {
                    return -1;
                }

                found = i;
            }
        }

        return found;
    }

    private static bool Matches(byte[] prg, int offset, string pattern)
    {
        if (offset + (pattern.Length / 2) > prg.Length)
        {
            return false;
        }

        for (var i = 0; i < pattern.Length; i += 2)
        {
            if (pattern[i] != '?' && prg[offset + (i / 2)] != (Hex(pattern[i]) << 4 | Hex(pattern[i + 1])))
            {
                return false;
            }
        }

        return true;
    }

    private static int Hex(char c) => c <= '9' ? c - '0' : c - 'A' + 10;
}
