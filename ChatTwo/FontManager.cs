using ChatTwo.Http;
using Dalamud;
using Dalamud.Interface.FontIdentifier;
using Dalamud.Interface;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Bindings.ImGui;

namespace ChatTwo;

public class FontManager
{
    public IFontHandle Axis = null!;
    public IFontHandle AxisItalic = null!;

    public IFontHandle RegularFont = null!;
    public IFontHandle? ItalicFont;

    public IFontHandle FontAwesome = null!;
    public IFontHandle InterfaceFont = null!;
    private IFontHandle? SidebarFont;

    internal IDisposable PushSidebarFont() => (SidebarFont ?? InterfaceFont).Push();
    private IFontHandle? PrivateFont;
    private IFontHandle? PrivateItalicFont;
    private IFontHandle? PrivateAxis;
    private IFontHandle? PrivateAxisItalic;
    private bool privateFontActive;
    private IFontHandle? SenderHeaderFont;
    private IFontHandle? PrivateSenderHeaderFont;
    private IFontHandle? activeSenderHeaderFont;
    public bool RebuildPending { get; set; }
    public int FontRevision { get; private set; }

    private static float SafeSize(float size) => float.IsFinite(size) ? Math.Clamp(size, 9f, 28f) : 12.75f;

    // All text rendering in a message area shares this scope, including rich chunks.
    public IDisposable PushMessageFont(bool isPrivate)
    {
        var previous = privateFontActive;
        var usePrivate = isPrivate && Plugin.Config.BeaconSeparatePmFontSize;
        var handle = Plugin.Config.FontsEnabled
            ? (usePrivate ? PrivateFont ?? RegularFont : RegularFont)
            : (usePrivate ? PrivateAxis ?? Axis : Axis);
        var pushed = handle.Push();
        privateFontActive = usePrivate;
        return new MessageFontScope(this, previous, pushed);
    }

    internal IDisposable? PushSenderHeaderFont()
    {
        var handle = privateFontActive ? PrivateSenderHeaderFont ?? SenderHeaderFont : SenderHeaderFont;
        if (handle == null) return null;
        var pushed = handle.Push();
        var previous = activeSenderHeaderFont;
        activeSenderHeaderFont = handle;
        return new SenderHeaderScope(this, previous, pushed);
    }

    private sealed class SenderHeaderScope(FontManager owner, IFontHandle? previous, IDisposable pushed) : IDisposable
    {
        public void Dispose()
        {
            try { pushed.Dispose(); }
            finally { owner.activeSenderHeaderFont = previous; }
        }
    }

    public IFontHandle MessageItalic => activeSenderHeaderFont ?? (Plugin.Config.FontsEnabled
        ? (privateFontActive ? PrivateItalicFont ?? PrivateAxisItalic ?? AxisItalic : ItalicFont ?? AxisItalic)
        : (privateFontActive ? PrivateAxisItalic ?? AxisItalic : AxisItalic));

    private sealed class MessageFontScope(FontManager owner, bool previous, IDisposable pushed) : IDisposable
    {
        public void Dispose()
        {
            try { pushed.Dispose(); }
            finally { owner.privateFontActive = previous; }
        }
    }

    public void RebuildIfRequested()
    {
        if (!RebuildPending) return;
        RebuildPending = false;
        BuildFonts();
    }

    private IFontHandle BuildMergedFont(IFontId font, float size, IFontId japanese, float japaneseSize, float symbolsSize)
    {
        return Plugin.Interface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk =>
        {
            var config = new SafeFontConfig { SizePt = size, GlyphRanges = Ranges };
            config.MergeFont = font.AddToBuildToolkit(tk, config);
            config.SizePt = japaneseSize;
            config.GlyphRanges = JpRange;
            japanese.AddToBuildToolkit(tk, config);
            config.SizePt = symbolsSize;
            tk.AddGameSymbol(config);
            tk.Font = config.MergeFont;
        }));
    }

    public readonly byte[] GameSymFont;

    private ushort[] Ranges = [];
    private ushort[] JpRange = [];

    public static readonly HashSet<float> AxisFontSizeList =
    [
        9.6f, 10f, 12f, 14f, 16f,
        18f, 18.4f, 20f, 23f, 34f,
        36f, 40f, 45f, 46f, 68f, 90f,
    ];

    public FontManager()
    {
        var filePath = Path.Combine(Plugin.Interface.ConfigDirectory.FullName, "FFXIV_Lodestone_SSF.ttf");
        if (File.Exists(filePath))
        {
            GameSymFont = File.ReadAllBytes(filePath);
        }
        else
        {
            GameSymFont = ServerCore.HttpClient.GetAsync("https://img.finalfantasyxiv.com/lds/pc/global/fonts/FFXIV_Lodestone_SSF.ttf")
                .Result
                .Content
                .ReadAsByteArrayAsync()
                .Result;

            Dalamud.Utility.FilesystemUtil.WriteAllBytesSafe(filePath, GameSymFont);
        }
    }

    private unsafe void SetUpRanges()
    {
        ushort[] BuildRange(IReadOnlyList<ushort>? chars, params nint[] ranges)
        {
            var builder = new ImFontGlyphRangesBuilderPtr(ImGuiNative.ImFontGlyphRangesBuilder());
            // text
            foreach (var range in ranges)
                builder.AddRanges((ushort*)range);

            // chars
            if (chars != null)
            {
                for (var i = 0; i < chars.Count; i += 2)
                {
                    if (chars[i] == 0)
                        break;

                    for (var j = (uint) chars[i]; j <= chars[i + 1]; j++)
                        builder.AddChar((ushort) j);
                }
            }

            // Ingame supported ranges
            var reader = new FdtReader(Plugin.DataManager.GetFile("common/font/axis_12.fdt")!.Data);
            foreach (var c in reader.Glyphs)
                builder.AddChar(c.Char);

            // various symbols
            // French
            // Romanian
            // builder.AddText("←→↑↓《》■※☀★★☆♥♡ヅツッシ☀☁☂℃℉°♀♂♠♣♦♣♧®©™€$£♯♭♪✓√◎◆◇♦■□〇●△▽▼▲‹›≤≥<«“”─＼～");
            builder.AddText("Œœ");
            builder.AddText("ĂăÂâÎîȘșȚț");

            // "Enclosed Alphanumerics" (partial) https://www.compart.com/en/unicode/block/U+2460
            for (var i = 0x2460; i <= 0x24B5; i++)
                builder.AddChar((char) i);

            builder.AddChar('⓪');
            return builder.BuildRangesToArray();
        }

        var ranges = new List<nint> { (nint)ImGui.GetIO().Fonts.GetGlyphRangesDefault() };
        foreach (var extraRange in Enum.GetValues<ExtraGlyphRanges>())
            if (Plugin.Config.ExtraGlyphRanges.HasFlag(extraRange))
                ranges.Add(extraRange.Range());

        Ranges = BuildRange(null, ranges.ToArray());
        JpRange = BuildRange(GlyphRangesJapanese.GlyphRanges);
    }

    public void BuildFonts()
    {
        // Settings request a rebuild for the next draw, before any font is pushed.
        Axis?.Dispose();
        AxisItalic?.Dispose();
        RegularFont?.Dispose();
        ItalicFont?.Dispose();
        FontAwesome?.Dispose();
        InterfaceFont?.Dispose();
        SidebarFont?.Dispose();
        SidebarFont = null;
        PrivateFont?.Dispose();
        PrivateItalicFont?.Dispose();
        PrivateAxis?.Dispose();
        PrivateAxisItalic?.Dispose();
        PrivateFont = PrivateItalicFont = PrivateAxis = PrivateAxisItalic = null;
        SenderHeaderFont?.Dispose();
        PrivateSenderHeaderFont?.Dispose();
        SenderHeaderFont = PrivateSenderHeaderFont = null;
        SetUpRanges();
        FontRevision++;

        var uiSize = SafeSize(Plugin.Config.BeaconInterfaceFontSize);
        InterfaceFont = BuildMergedFont(
            new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkRegular), uiSize,
            new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkMedium), uiSize, uiSize);
        if (Plugin.Config.BeaconSeparateSidebarFontSize)
        {
            float sidebarSize = SafeSize(Plugin.Config.BeaconSidebarFontSize);
            if (Math.Abs(sidebarSize - uiSize) > .001f)
                SidebarFont = BuildMergedFont(
                    new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkRegular), sidebarSize,
                    new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkMedium), sidebarSize, sidebarSize);
        }

        Axis = Plugin.Interface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, SizeInPx(Plugin.Config.FontSizeV2)));
        AxisItalic = Plugin.Interface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, SizeInPx(Plugin.Config.FontSizeV2))
        {
            SkewStrength = SizeInPx(Plugin.Config.FontSizeV2) / 6
        });

        FontAwesome = Plugin.Interface.UiBuilder.FontAtlas.NewDelegateFontHandle(e =>
        {
            e.OnPreBuild(tk => tk.AddFontAwesomeIconFont(new SafeFontConfig { SizePx = SizeInPx(uiSize) }));
            e.OnPostBuild(tk => tk.FitRatio(tk.Font));
        });

        RegularFont = Plugin.Interface.UiBuilder.FontAtlas.NewDelegateFontHandle(
            e => e.OnPreBuild(
                tk =>
                {
                    var config = new SafeFontConfig {SizePt = Plugin.Config.GlobalFontV2.SizePt, GlyphRanges = Ranges};
                    config.MergeFont = Plugin.Config.GlobalFontV2.FontId.AddToBuildToolkit(tk, config);

                    config.SizePt = Plugin.Config.JapaneseFontV2.SizePt;
                    config.GlyphRanges = JpRange;
                    Plugin.Config.JapaneseFontV2.FontId.AddToBuildToolkit(tk, config);

                    config.SizePt = Plugin.Config.SymbolsFontSizeV2;
                    tk.AddGameSymbol(config);

                    tk.Font = config.MergeFont;
                }
            ));

        if (Plugin.Config.ItalicEnabled)
        {
            ItalicFont = Plugin.Interface.UiBuilder.FontAtlas.NewDelegateFontHandle(
                e => e.OnPreBuild(
                    tk =>
                    {
                        var config = new SafeFontConfig {SizePt = Plugin.Config.ItalicFontV2.SizePt, GlyphRanges = Ranges};
                        config.MergeFont = Plugin.Config.ItalicFontV2.FontId.AddToBuildToolkit(tk, config);

                        config.SizePt = Plugin.Config.JapaneseFontV2.SizePt;
                        config.GlyphRanges = JpRange;
                        Plugin.Config.JapaneseFontV2.FontId.AddToBuildToolkit(tk, config);

                        config.SizePt = Plugin.Config.SymbolsFontSizeV2;
                        tk.AddGameSymbol(config);

                        tk.Font = config.MergeFont;
                    }
                ));
        }
        else
        {
            ItalicFont = null;
        }

        if (Plugin.Config.BeaconSeparatePmFontSize)
        {
            var pmSize = SafeSize(Plugin.Config.BeaconPmFontSize);
            var cfg = Plugin.Config;
            var ratio = pmSize / MathF.Max(1f, cfg.GlobalFontV2.SizePt);
            var jpSize = SafeSize(cfg.JapaneseFontV2.SizePt * ratio);
            var symbolSize = SafeSize(cfg.SymbolsFontSizeV2 * ratio);
            PrivateAxis = Plugin.Interface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, SizeInPx(pmSize)));
            PrivateAxisItalic = Plugin.Interface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, SizeInPx(pmSize))
            {
                SkewStrength = SizeInPx(pmSize) / 6
            });
            if (cfg.FontsEnabled)
            {
                PrivateFont = BuildMergedFont(cfg.GlobalFontV2.FontId, pmSize, cfg.JapaneseFontV2.FontId, jpSize, symbolSize);
                if (cfg.ItalicEnabled)
                    PrivateItalicFont = BuildMergedFont(cfg.ItalicFontV2.FontId, SafeSize(cfg.ItalicFontV2.SizePt * ratio), cfg.JapaneseFontV2.FontId, jpSize, symbolSize);
            }
        }

        // Header fonts are built once per settings/font change, never in the
        // message loop. Reuse the existing message font when set to 100%.
        var headerRatio = Math.Clamp(Plugin.Config.BeaconMessengerHeaderPercent, 65, 100) / 100f;
        if (headerRatio < 1f)
        {
            var cfg = Plugin.Config;
            float baseSize = cfg.FontsEnabled ? cfg.GlobalFontV2.SizePt : cfg.FontSizeV2;
            IFontHandle Header(float size)
            {
                float scaled = MathF.Max(6f, size * headerRatio);
                if (!cfg.FontsEnabled)
                    return Plugin.Interface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, SizeInPx(scaled)));
                float ratio = scaled / MathF.Max(1f, cfg.GlobalFontV2.SizePt);
                return BuildMergedFont(cfg.GlobalFontV2.FontId, scaled, cfg.JapaneseFontV2.FontId,
                    MathF.Max(6f, cfg.JapaneseFontV2.SizePt * ratio), MathF.Max(6f, cfg.SymbolsFontSizeV2 * ratio));
            }
            SenderHeaderFont = Header(baseSize);
            if (cfg.BeaconSeparatePmFontSize)
                PrivateSenderHeaderFont = Header(SafeSize(cfg.BeaconPmFontSize));
        }
    }

    public static float SizeInPt(float px) => (float) (px * 3.0 / 4.0);
    public static float SizeInPx(float pt) => (float) (pt * 4.0 / 3.0);
    public static float GetFontSize() => Plugin.Config.FontsEnabled ? Plugin.Config.GlobalFontV2.SizePx : SizeInPx(Plugin.Config.FontSizeV2);
}
