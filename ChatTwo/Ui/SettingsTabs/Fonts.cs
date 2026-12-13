using ChatTwo.Resources;
using ChatTwo.Util;
using Dalamud;
using Dalamud.Interface.FontIdentifier;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace ChatTwo.Ui.SettingsTabs;

public class Fonts : ISettingsTab
{
    private Configuration Mutable { get; }

    public string Name => Language.Options_Fonts_Tab + "###tabs-fonts";

    public Fonts(Configuration mutable)
    {
        Mutable = mutable;
    }

    public void Draw(bool _)
    {
        using var wrap = ImRaii.TextWrapPos(0.0f);

        ImGui.TextColored(Mutable.BeaconAccent, "Interface");
        ImGui.SliderFloat("Interface font size", ref Mutable.BeaconInterfaceFontSize, 9f, 22f, "%.1f pt");
        ImGuiUtil.HelpText("Tabs, buttons, settings and the message input. The main chat sidebar can have its own size below.");
        if (ImGui.Button("Reset##interface")) Mutable.BeaconInterfaceFontSize = 12.75f;
        ImGui.Spacing();
        ImGui.TextColored(Mutable.BeaconAccent, "Main chat sidebar");
        ImGui.Checkbox("Use separate main chat sidebar font", ref Mutable.BeaconSeparateSidebarFontSize);
        using (ImRaii.Disabled(!Mutable.BeaconSeparateSidebarFontSize))
        {
            ImGui.SliderFloat("Main chat sidebar font size", ref Mutable.BeaconSidebarFontSize, 9f, 28f, "%.1f pt");
            if (ImGui.Button("Reset##sidebar-font")) Mutable.BeaconSidebarFontSize = 12.75f;
        }
        ImGuiUtil.HelpText("Changes the text size of channels, conversation names, headings and sidebar buttons, not the width or chat message font. Save to apply.");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(Mutable.BeaconAccent, "Message text");
        ImGui.Checkbox("Enable custom message fonts", ref Mutable.FontsEnabled);
        ImGui.Spacing();

        if (!Mutable.FontsEnabled)
        {
            ImGuiUtil.FontSizeCombo("Message font size", ref Mutable.FontSizeV2);
        }
        else
        {
            var globalChooser = ImGuiUtil.FontChooser("Message font", Mutable.GlobalFontV2, false, ref _);
            globalChooser?.ResultTask.ContinueWith(r =>
            {
                if (r.IsCompletedSuccessfully)
                    Mutable.GlobalFontV2 = r.Result;
            });
            ImGui.SameLine();
            if (ImGui.Button("Reset##global"))
                Mutable.GlobalFontV2 = new SingleFontSpec{ FontId = new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkRegular), SizePt = 12.75f };

            ImGuiUtil.HelpText("Font family and size for non-Japanese chat messages. Does not change the interface font.");
            ImGuiUtil.WarningText(Language.Options_Font_Warning);
            ImGui.Spacing();

            // LocaleNames being null means it is likely a game font which all support JP symbols
            var japaneseChooser = ImGuiUtil.FontChooser(Language.Options_JapaneseFont_Name, Mutable.JapaneseFontV2, false, ref _, id => !id.LocaleNames?.ContainsKey("ja-jp") ?? false, "いろはにほへと   ちりぬるを");
            japaneseChooser?.ResultTask.ContinueWith(r =>
            {
                if (r.IsCompletedSuccessfully)
                    Mutable.JapaneseFontV2 = r.Result;
            });
            ImGui.SameLine();
            if (ImGui.Button("Reset##japanese"))
                Mutable.JapaneseFontV2 = new SingleFontSpec{ FontId = new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkMedium), SizePt = 12.75f };

            ImGuiUtil.HelpText(string.Format(Language.Options_JapaneseFont_Description, Plugin.PluginName));
            ImGui.Spacing();

            var italicChooser = ImGuiUtil.FontChooser(Language.Options_ItalicFont_Name, Mutable.ItalicFontV2, true, ref Mutable.ItalicEnabled);
            italicChooser?.ResultTask.ContinueWith(r =>
            {
                if (r.IsCompletedSuccessfully)
                    Mutable.ItalicFontV2 = r.Result;
            });
            ImGui.SameLine();
            if (ImGui.Button("Reset##italic"))
            {
                Mutable.ItalicEnabled = false;
                Mutable.ItalicFontV2 = new SingleFontSpec{ FontId = new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkRegular), SizePt = 12.75f };
            }

            ImGuiUtil.HelpText(string.Format(Language.Options_Italic_Description, Plugin.PluginName));
            ImGui.Spacing();

            if (ImGui.CollapsingHeader(Language.Options_ExtraGlyphs_Name))
            {
                ImGuiUtil.HelpText(string.Format(Language.Options_ExtraGlyphs_Description, Plugin.PluginName));

                var range = (int) Mutable.ExtraGlyphRanges;
                foreach (var extra in Enum.GetValues<ExtraGlyphRanges>())
                    ImGui.CheckboxFlags(extra.Name(), ref range, (int) extra);

                Mutable.ExtraGlyphRanges = (ExtraGlyphRanges) range;
            }

            ImGui.Spacing();
        }

        ImGuiUtil.FontSizeCombo(Language.Options_SymbolsFontSize_Name, ref Mutable.SymbolsFontSizeV2);
        ImGuiUtil.HelpText(Language.Options_SymbolsFontSize_Description);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(Mutable.BeaconAccent, "Private messages");
        ImGui.Checkbox("Use separate PM font size", ref Mutable.BeaconSeparatePmFontSize);
        using (ImRaii.Disabled(!Mutable.BeaconSeparatePmFontSize))
        {
            ImGui.SliderFloat("PM font size", ref Mutable.BeaconPmFontSize, 9f, 28f, "%.1f pt");
            if (ImGui.Button("Reset##pm")) Mutable.BeaconPmFontSize = 12.75f;
        }
        ImGuiUtil.HelpText("Applies to private conversation messages and bubbles; uses the selected message font family.");
        ImGui.Spacing();
    }
}
