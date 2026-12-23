using System.Collections;
using ChatTwo.Code;
using ChatTwo.GameFunctions.Types;
using ChatTwo.Resources;
using ChatTwo.Util;
using Dalamud;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.FontIdentifier;
using Dalamud.Bindings.ImGui;
using Lumina.Text.ReadOnly;

namespace ChatTwo;

[Serializable]
public class ConfigKeyBind
{
    public ModifierFlag Modifier;
    public VirtualKey Key;

    public override string ToString()
    {
        var modString = "";
        if (Modifier.HasFlag(ModifierFlag.Ctrl))
            modString += Language.Keybind_Modifier_Ctrl + " + ";
        if (Modifier.HasFlag(ModifierFlag.Shift))
            modString += Language.Keybind_Modifier_Shift + " + ";
        if (Modifier.HasFlag(ModifierFlag.Alt))
            modString += Language.Keybind_Modifier_Alt + " + ";
        return modString+Key.GetFancyName();
    }
}

[Serializable]
public enum MigrationStatus
{
    NotStarted,
    Started,
    Copied,
    Failed,
    Finished,
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    private const int LatestVersion = 6;

    public int Version { get; set; } = LatestVersion;

    public bool HideChat = true;
    public bool HideDuringCutscenes = true;
    public bool HideWhenNotLoggedIn = true;
    public bool HideWhenUiHidden = true;
    public bool HideInLoadingScreens;
    public bool HideInBattle;
    public bool HideWhenInactive;
    public int InactivityHideTimeout = 10;
    public bool InactivityHideActiveDuringBattle = true;

    public Dictionary<ChatType, (ChatSource, ChatSource)> InactivityHideChannelsV2 = [];
    public bool InactivityHideExtraChatAll = true;
    public HashSet<Guid> InactivityHideExtraChatChannels = [];
    public bool ShowHideButton = true;
    public bool BeaconShowMessageLength = true;
    public bool NativeItemTooltips = true;
    // 0 = lightweight overlay, 1 = detailed/native, 2 = disabled.
    public int BeaconLinkPreviewMode;
    public bool PrettierTimestamps = true;
    public bool MoreCompactPretty;
    public bool HideSameTimestamps;
    public bool ShowNoviceNetwork;
    public bool SidebarTabView = true;
    public bool BeaconShowSidebarSearch = false;
    public bool BeaconShowSidebarConversations = false;
    public bool BeaconBottomTabs;
    public bool BeaconDirectTextSelection;
    // Width in logical UI pixels; the settings splitter saves independently of form edits.
    public float BeaconSettingsSidebarWidth = 225f;
    public bool BeaconThemeEnabled = true;
    public bool BeaconStacked = false;
    // One-time upgrade to the inline-first layout; subsequent choices are retained.
    public bool BeaconInlineLayoutMigrated;
    public bool BeaconAutoTellPopouts = true;
    public bool BeaconAutoOutgoingTellPopouts = false;
    public bool BeaconLongPrivateDraftPreview = true;
    public bool BeaconReopenTellPopouts = true;
    public int BeaconMaxTellPopouts = 12;
    public bool BeaconFriends = true;
    public bool BeaconSync = false;
    public bool BeaconMentions = true;
    public bool BeaconTellSound;
    public bool BeaconMentionSound;
    public bool BeaconFriendSound;
    public bool BeaconPartySound;
    public bool BeaconQuiet;
    public string BeaconKeywords = "";
    public string BeaconTellWav = "";
    public string BeaconMentionWav = "";
    public string BeaconFriendWav = "";
    public BeaconSoundChoice? BeaconTellAudio;
    public BeaconSoundChoice? BeaconMentionAudio;
    public BeaconSoundChoice? BeaconFriendAudio;
    public BeaconSoundChoice? BeaconPartyAudio;
    public Dictionary<ChatType, BeaconChannelSound> BeaconChannelSounds = new();
    public Dictionary<string, BeaconSoundChoice> BeaconConversationSounds = new(StringComparer.Ordinal);

    public BeaconSoundChoice SoundFor(int kind) => kind switch
    {
        0 => BeaconTellAudio ?? BeaconSoundChoice.Legacy(BeaconTellWav),
        1 => BeaconMentionAudio ?? BeaconSoundChoice.Legacy(BeaconMentionWav),
        3 => BeaconPartyAudio ?? new BeaconSoundChoice { BuiltInChime = -1 },
        _ => BeaconFriendAudio ?? BeaconSoundChoice.Legacy(BeaconFriendWav)
    };

    public System.Numerics.Vector4 BeaconAccent = new(1f,.63f,.25f,1f);
    public System.Numerics.Vector4 BeaconFriendColor = new(1f,.63f,.25f,1f);
    public bool BeaconMentionHighlight = true;
    public float BeaconMentionHighlightOpacity = .14f;
    public bool BeaconMentionAccentBar = true;
    public System.Numerics.Vector4 BeaconMentionColor = new(1f,.80f,.48f,1f);
    public System.Numerics.Vector4 BeaconBackground = new(.075f,.085f,.105f,1f);
    public System.Numerics.Vector4 BeaconTabColor = new(.32f,.20f,.09f,1f);
    public System.Numerics.Vector4 BeaconControlColor = new(.14f,.16f,.20f,1f);
    public System.Numerics.Vector4 BeaconGlowColor = new(1f,.63f,.25f,1f);
    public float BeaconGlowStrength = .55f;
    public bool BeaconUnreadTabGlow = true;
    public bool BeaconUnreadTabPulse = true;
    public bool BeaconUnreadPulseUntilRead;
    public System.Numerics.Vector4 BeaconPrivateColor = new(.075f,.085f,.105f,1f);
    public bool BeaconSeparatePrivateColor = false;
    public bool BeaconConversationList = true;
    public bool BeaconConversationWorlds = false;
    public bool BeaconOwnWorld = false;
    public bool BeaconMessengerPrivateLayout = true;
    public bool BeaconPreferPrivateInput = true;
    public bool BeaconKeepPrivateInputAfterSend = false;
    public bool BeaconMessengerAllChats;
    public bool BeaconCompactMessenger = true;
    public bool BeaconMessengerNamesAbove = true;
    // 0 = global, 1 = names above, 2 = hybrid inline.
    public Dictionary<ChatType, int> BeaconChannelLayouts = new();
    public bool BeaconHybridHideOwnName = false;

    internal int MessengerLayoutFor(ChatType type)
    {
        if (type == ChatType.TellOutgoing) type = ChatType.TellIncoming;
        if (BeaconChannelLayouts != null && BeaconChannelLayouts.TryGetValue(type, out var mode))
            return Math.Clamp(mode, 0, 2);
        return type is ChatType.Party or ChatType.CrossParty or ChatType.Alliance or
            ChatType.Shout or ChatType.Yell ? 2 : 0;
    }
    public bool BeaconMessengerGroupMessages = true;
    public bool BeaconMessengerRememberSide = true;
    public int BeaconMessengerHeaderPercent = 80;
    public int BeaconMessengerHeaderMinutes = 5;
    public bool BeaconCompactChannelLabels = true;
    public bool BeaconInlineMessengerTimes;
    public bool BeaconCustomBubbleColors;
    public bool BeaconSeparateMessageColor;
    public System.Numerics.Vector4 BeaconMessageTextColor = new(1f,1f,1f,1f);
    public bool BeaconCustomNameColor;
    public System.Numerics.Vector4 BeaconNameColor = new(.45f,.78f,.91f,1f);
    public bool BeaconCustomFriendNameColor;
    public System.Numerics.Vector4 BeaconFriendNameColor = new(.95f,.60f,.78f,1f);
    public Dictionary<string, System.Numerics.Vector4> BeaconPersonalNameColors = new(StringComparer.Ordinal);
    public System.Numerics.Vector4 BeaconIncomingBubbleColor = new(.14f,.16f,.20f,.85f);
    public System.Numerics.Vector4 BeaconOutgoingBubbleColor = new(.23f,.42f,.58f,.90f);
    public float BeaconBubbleRounding = 8f;
    public System.Numerics.Vector4 BeaconLightlessColor = new(.70f,.54f,1f,1f);
    public System.Numerics.Vector4 BeaconPlayerSyncColor = new(.34f,.73f,1f,1f);
    public System.Numerics.Vector4 BeaconSnowcloakColor = new(.38f,.84f,.69f,1f);
    public string BeaconFriendSymbol = "♥";
    public string BeaconLightlessSymbol = "[LL]";
    public string BeaconPlayerSyncSymbol = "[PS]";
    public string BeaconSnowcloakSymbol = "[SC]";

    public bool PrintChangelog = false;
    public bool OnlyPreviewIf;
    public int PreviewMinimum = 1;
    public PreviewPosition PreviewPosition = PreviewPosition.Inside;
    public CommandHelpSide CommandHelpSide = CommandHelpSide.None;
    public KeybindMode KeybindMode = KeybindMode.Strict;
    public LanguageOverride LanguageOverride = LanguageOverride.None;
    public bool CanMove = true;
    public bool CanResize = true;
    public bool ShowTitleBar;
    public bool ShowPopOutTitleBar = true;
    public bool DatabaseBattleMessages;
    public bool DatabaseGatherCraftMessages;
    public bool LoadPreviousSession = true;
    public bool FilterIncludePreviousSessions = true;
    // One-time migration for older ChatBeacon configs; later choices are respected.
    public bool BeaconHistoryDefaultsMigrated;
    public bool BeaconGroupInputDefaultsMigrated;
    public bool SortAutoTranslate;
    public bool CollapseDuplicateMessages;
    public bool CollapseKeepUniqueLinks;
    public bool PlaySounds = true;
    public bool KeepInputFocus = true;
    public int MaxLinesToRender = 10_000; // 1-10000
    public bool Use24HourClock;

    public bool ShowEmotes = true;
    public bool BeaconLegacyBareEmotes;
    public bool BeaconSearchUnknownEmotes;
    public HashSet<string> BlockedEmotes = [];

    public bool FontsEnabled = true;
    public ExtraGlyphRanges ExtraGlyphRanges = 0;
    public float FontSizeV2 = 12.75f;
    public float BeaconInterfaceFontSize = 12.75f;
    public bool BeaconSeparatePmFontSize;
    public float BeaconPmFontSize = 12.75f;
    public float SymbolsFontSizeV2 = 12.75f;
    public SingleFontSpec GlobalFontV2 = new()
    {
        // dalamud only ships KR as regular, which chat2 used previously for global fonts
        FontId = new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkRegular),
        SizePt = 12.75f,
    };
    public SingleFontSpec JapaneseFontV2 = new()
    {
        FontId = new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkMedium),
        SizePt = 12.75f,
    };
    public bool ItalicEnabled;
    public SingleFontSpec ItalicFontV2 = new()
    {
        FontId = new DalamudAssetFontAndFamilyId(DalamudAsset.NotoSansCjkRegular),
        SizePt = 12.75f,
    };

    public float TooltipOffset;
    public float WindowAlpha = 100f;
    public Dictionary<ChatType, uint> ChatColours = new();
    public List<Tab> Tabs = [];

    public bool OverrideStyle;
    public string? ChosenStyle;

    public ConfigKeyBind? ChatTabForward;
    public ConfigKeyBind? ChatTabBackward;

    // Webinterface
    public bool WebinterfaceEnabled;
    public bool WebinterfaceAutoStart;
    public string WebinterfacePassword = WebinterfaceUtil.GenerateSimpleAuthCode();
    public int WebinterfacePort = 9000;
    public HashSet<string> AuthStore = [];
    public int WebinterfaceMaxLinesToSend = 1000; // 1-10000

    // Migration safety
    public MigrationStatus MigrationStatus = MigrationStatus.NotStarted;

    public void UpdateFrom(Configuration other, bool backToOriginal)
    {
        if (backToOriginal)
            foreach (var tab in Tabs.Where(t => t.PopOut))
                tab.PopOut = false;

        BeaconSettingsSidebarWidth = float.IsFinite(other.BeaconSettingsSidebarWidth) ? Math.Clamp(other.BeaconSettingsSidebarWidth, 135f, 600f) : 225f;
        BeaconThemeEnabled = other.BeaconThemeEnabled;
        BeaconStacked = other.BeaconStacked;
        BeaconInlineLayoutMigrated = other.BeaconInlineLayoutMigrated;
        BeaconAutoTellPopouts = other.BeaconAutoTellPopouts;
        BeaconAutoOutgoingTellPopouts = other.BeaconAutoOutgoingTellPopouts;
        BeaconLongPrivateDraftPreview = other.BeaconLongPrivateDraftPreview;
        BeaconReopenTellPopouts = other.BeaconReopenTellPopouts;
        BeaconMaxTellPopouts = Math.Clamp(other.BeaconMaxTellPopouts, 1, 20);
        BeaconFriends = other.BeaconFriends;
        BeaconSync = other.BeaconSync;
        BeaconMentions = other.BeaconMentions;
        BeaconTellSound = other.BeaconTellSound;
        BeaconMentionSound = other.BeaconMentionSound;
        BeaconFriendSound = other.BeaconFriendSound;
        BeaconPartySound = other.BeaconPartySound;
        BeaconQuiet = other.BeaconQuiet;
        BeaconKeywords = other.BeaconKeywords;
        BeaconTellWav = other.BeaconTellWav;
        BeaconMentionWav = other.BeaconMentionWav;
        BeaconFriendWav = other.BeaconFriendWav;
        BeaconTellAudio = other.SoundFor(0).Clone();
        BeaconMentionAudio = other.SoundFor(1).Clone();
        BeaconFriendAudio = other.SoundFor(2).Clone();
        BeaconPartyAudio = other.SoundFor(3).Clone();
        BeaconChannelSounds = (other.BeaconChannelSounds ?? new())
            .Where(kv => BeaconChannelSound.Supports(kv.Key) && kv.Value != null)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
        BeaconConversationSounds = (other.BeaconConversationSounds ?? new())
            .Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.Ordinal);

        BeaconAccent = other.BeaconAccent;
        BeaconFriendColor = other.BeaconFriendColor;
        BeaconMentionColor = other.BeaconMentionColor;
        BeaconMentionHighlight = other.BeaconMentionHighlight;
        BeaconMentionHighlightOpacity = other.BeaconMentionHighlightOpacity;
        BeaconMentionAccentBar = other.BeaconMentionAccentBar;
        BeaconBackground = other.BeaconBackground;
        BeaconTabColor = other.BeaconTabColor;
        BeaconControlColor = other.BeaconControlColor;
        BeaconGlowColor = other.BeaconGlowColor;
        BeaconGlowStrength = other.BeaconGlowStrength;
        BeaconUnreadTabGlow = other.BeaconUnreadTabGlow;
        BeaconUnreadTabPulse = other.BeaconUnreadTabPulse;
        BeaconUnreadPulseUntilRead = other.BeaconUnreadPulseUntilRead;
        BeaconPrivateColor = other.BeaconPrivateColor;
        BeaconSeparatePrivateColor = other.BeaconSeparatePrivateColor;
        BeaconConversationList = other.BeaconConversationList;
        BeaconConversationWorlds = other.BeaconConversationWorlds;
        BeaconOwnWorld = other.BeaconOwnWorld;
        BeaconMessengerPrivateLayout = other.BeaconMessengerPrivateLayout;
        BeaconPreferPrivateInput = other.BeaconPreferPrivateInput;
        BeaconKeepPrivateInputAfterSend = other.BeaconKeepPrivateInputAfterSend;
        BeaconMessengerAllChats = other.BeaconMessengerAllChats;
        BeaconCompactMessenger = other.BeaconCompactMessenger;
        BeaconMessengerNamesAbove = other.BeaconMessengerNamesAbove;
        BeaconChannelLayouts = (other.BeaconChannelLayouts ?? new()).ToDictionary(kv => kv.Key, kv => kv.Value);
        BeaconHybridHideOwnName = other.BeaconHybridHideOwnName;
        BeaconMessengerGroupMessages = other.BeaconMessengerGroupMessages;
        BeaconMessengerRememberSide = other.BeaconMessengerRememberSide;
        BeaconMessengerHeaderPercent = other.BeaconMessengerHeaderPercent;
        BeaconMessengerHeaderMinutes = other.BeaconMessengerHeaderMinutes;
        BeaconCompactChannelLabels = other.BeaconCompactChannelLabels;
        BeaconInlineMessengerTimes = other.BeaconInlineMessengerTimes;
        BeaconCustomBubbleColors = other.BeaconCustomBubbleColors;
        BeaconSeparateMessageColor = other.BeaconSeparateMessageColor;
        BeaconMessageTextColor = other.BeaconMessageTextColor;
        BeaconCustomNameColor = other.BeaconCustomNameColor;
        BeaconNameColor = other.BeaconNameColor;
        BeaconCustomFriendNameColor = other.BeaconCustomFriendNameColor;
        BeaconFriendNameColor = other.BeaconFriendNameColor;
        BeaconPersonalNameColors = (other.BeaconPersonalNameColors ?? new())
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        BeaconIncomingBubbleColor = other.BeaconIncomingBubbleColor;
        BeaconOutgoingBubbleColor = other.BeaconOutgoingBubbleColor;
        BeaconBubbleRounding = float.IsFinite(other.BeaconBubbleRounding) ? Math.Clamp(other.BeaconBubbleRounding, 0f, 18f) : 8f;
        BeaconLightlessColor = other.BeaconLightlessColor;
        BeaconPlayerSyncColor = other.BeaconPlayerSyncColor;
        BeaconSnowcloakColor = other.BeaconSnowcloakColor;
        BeaconFriendSymbol = other.BeaconFriendSymbol;
        BeaconLightlessSymbol = other.BeaconLightlessSymbol;
        BeaconPlayerSyncSymbol = other.BeaconPlayerSyncSymbol;
        BeaconSnowcloakSymbol = other.BeaconSnowcloakSymbol;
        HideChat = other.HideChat;
        HideDuringCutscenes = other.HideDuringCutscenes;
        HideWhenNotLoggedIn = other.HideWhenNotLoggedIn;
        HideWhenUiHidden = other.HideWhenUiHidden;
        HideInLoadingScreens = other.HideInLoadingScreens;
        HideInBattle = other.HideInBattle;
        HideWhenInactive = other.HideWhenInactive;
        InactivityHideTimeout = other.InactivityHideTimeout;
        InactivityHideActiveDuringBattle = other.InactivityHideActiveDuringBattle;
        InactivityHideChannelsV2 = other.InactivityHideChannelsV2.ToDictionary(pair => pair.Key, pair => pair.Value);
        InactivityHideExtraChatAll = other.InactivityHideExtraChatAll;
        InactivityHideExtraChatChannels = other.InactivityHideExtraChatChannels.ToHashSet();
        ShowHideButton = other.ShowHideButton;
        BeaconShowMessageLength = other.BeaconShowMessageLength;
        NativeItemTooltips = other.NativeItemTooltips;
        BeaconLinkPreviewMode = RegressionPolicy.NormalizeLinkPreviewMode(other.BeaconLinkPreviewMode);
        PrettierTimestamps = other.PrettierTimestamps;
        MoreCompactPretty = other.MoreCompactPretty;
        HideSameTimestamps = other.HideSameTimestamps;
        ShowNoviceNetwork = other.ShowNoviceNetwork;
        SidebarTabView = other.SidebarTabView;
        BeaconShowSidebarSearch = other.BeaconShowSidebarSearch;
        BeaconShowSidebarConversations = other.BeaconShowSidebarConversations;
        BeaconBottomTabs = !other.SidebarTabView && other.BeaconBottomTabs;
        BeaconDirectTextSelection = other.BeaconDirectTextSelection;
        PrintChangelog = other.PrintChangelog;
        OnlyPreviewIf = other.OnlyPreviewIf;
        PreviewMinimum = other.PreviewMinimum;
        PreviewPosition = other.PreviewPosition;
        CommandHelpSide = other.CommandHelpSide;
        KeybindMode = other.KeybindMode;
        LanguageOverride = other.LanguageOverride;
        CanMove = other.CanMove;
        CanResize = other.CanResize;
        ShowTitleBar = other.ShowTitleBar;
        ShowPopOutTitleBar = other.ShowPopOutTitleBar;
        DatabaseBattleMessages = other.DatabaseBattleMessages;
        DatabaseGatherCraftMessages = other.DatabaseGatherCraftMessages;
        BeaconHistoryDefaultsMigrated = other.BeaconHistoryDefaultsMigrated;
        BeaconGroupInputDefaultsMigrated = other.BeaconGroupInputDefaultsMigrated;
        LoadPreviousSession = other.LoadPreviousSession;
        FilterIncludePreviousSessions = other.FilterIncludePreviousSessions;
        SortAutoTranslate = other.SortAutoTranslate;
        CollapseDuplicateMessages = other.CollapseDuplicateMessages;
        CollapseKeepUniqueLinks = other.CollapseKeepUniqueLinks;
        PlaySounds = other.PlaySounds;
        KeepInputFocus = other.KeepInputFocus;
        MaxLinesToRender = other.MaxLinesToRender;
        Use24HourClock = other.Use24HourClock;
        ShowEmotes = other.ShowEmotes;
        BeaconLegacyBareEmotes = other.BeaconLegacyBareEmotes;
        BeaconSearchUnknownEmotes = other.BeaconSearchUnknownEmotes;
        BlockedEmotes = other.BlockedEmotes;
        FontsEnabled = other.FontsEnabled;
        ItalicEnabled = other.ItalicEnabled;
        ExtraGlyphRanges = other.ExtraGlyphRanges;
        FontSizeV2 = other.FontSizeV2;
        BeaconInterfaceFontSize = other.BeaconInterfaceFontSize;
        BeaconSeparatePmFontSize = other.BeaconSeparatePmFontSize;
        BeaconPmFontSize = other.BeaconPmFontSize;
        GlobalFontV2 = other.GlobalFontV2;
        JapaneseFontV2 = other.JapaneseFontV2;
        ItalicFontV2 = other.ItalicFontV2;
        SymbolsFontSizeV2 = other.SymbolsFontSizeV2;
        TooltipOffset = other.TooltipOffset;
        WindowAlpha = other.WindowAlpha;
        ChatColours = other.ChatColours.ToDictionary(entry => entry.Key, entry => entry.Value);
        Tabs = other.Tabs.Select(t => t.Clone()).ToList();
        OverrideStyle = other.OverrideStyle;
        ChosenStyle = other.ChosenStyle;
        ChatTabForward = other.ChatTabForward;
        ChatTabBackward = other.ChatTabBackward;
        WebinterfaceEnabled = other.WebinterfaceEnabled;
        WebinterfaceAutoStart = other.WebinterfaceAutoStart;
        WebinterfacePassword = other.WebinterfacePassword;
        WebinterfacePort = other.WebinterfacePort;
        WebinterfaceMaxLinesToSend = other.WebinterfaceMaxLinesToSend;
        MigrationStatus = other.MigrationStatus;
    }
}

[Serializable]
public enum UnreadMode
{
    All,
    Unseen,
    None,
}

public static class UnreadModeExt
{
    public static string Name(this UnreadMode mode) => mode switch
    {
        UnreadMode.All => Language.UnreadMode_All,
        UnreadMode.Unseen => Language.UnreadMode_Unseen,
        UnreadMode.None => Language.UnreadMode_None,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static string? Tooltip(this UnreadMode mode) => mode switch
    {
        UnreadMode.All => Language.UnreadMode_All_Tooltip,
        UnreadMode.Unseen => Language.UnreadMode_Unseen_Tooltip,
        UnreadMode.None => Language.UnreadMode_None_Tooltip,
        _ => null,
    };
}

[Serializable]
public class Tab
{
    public string Name = Language.Tab_DefaultName;

    public Dictionary<ChatType, (ChatSource, ChatSource)> SelectedChannels = new();
    public bool ExtraChatAll;
    public HashSet<Guid> ExtraChatChannels = [];

    public UnreadMode UnreadMode = UnreadMode.Unseen;
    public bool UnhideOnActivity;
    public bool DisplayTimestamp = true;
    public InputChannel? Channel;
    public bool PopOut;
    public bool IndependentOpacity;
    public float Opacity = 100f;
    public bool InputDisabled;
    public bool SupportsInput;

    public bool CanMove = true;
    public bool CanResize = true;

    public bool IndependentHide;
    public bool HideDuringCutscenes = true;
    public bool HideWhenNotLoggedIn = true;
    public bool HideWhenUiHidden = true;
    public bool HideInLoadingScreens;
    public bool HideInBattle;
    public bool HideWhenInactive;

    public bool IsTempTab;
    public bool BeaconConversation;
    // Explicitly docked via the conversation menu; automatic tells respect this choice.
    public bool BeaconKeepConversationDocked;
    public bool AllSenderMessages;
    public TellTarget TellTarget = TellTarget.Empty();

    // Transient UI request for an automatically opened private window.
    [NonSerialized] internal bool BeaconAutoRevealPending;
    [NonSerialized] public uint Unread;
    [NonSerialized] internal long BeaconLastUnreadAt;
    [NonSerialized] public uint LastSendUnread;
    [NonSerialized] public long LastActivity;
    [NonSerialized] public MessageList Messages = new();

    [NonSerialized] public UsedChannel CurrentChannel = new();

    [NonSerialized] public Guid Identifier = Guid.NewGuid();

    internal InputChannel EffectiveInputChannel => CurrentChannel.UseTempChannel
        ? CurrentChannel.TempChannel : Channel ?? CurrentChannel.Channel;

    internal TellTarget? ResolveInputTellTarget()
    {
        // Never allow a stale recipient to override a group channel.
        if (EffectiveInputChannel != InputChannel.Tell) return null;
        if (CurrentChannel.UseTempChannel) return CurrentChannel.TempTellTarget;
        if (Channel == InputChannel.Tell && TellTarget.IsSet()) return TellTarget;
        return CurrentChannel.TellTarget;
    }

    public bool Matches(Message message)
    {
        if (BeaconConversation && TellTarget.IsSet())
        {
            // The new conversation tabs match public character link + world, never a zero ID.
            if (message.Code.Type is not (ChatType.TellIncoming or ChatType.TellOutgoing)) return false;
            return message.SenderSource.Payloads.OfType<Dalamud.Game.Text.SeStringHandling.Payloads.PlayerPayload>()
                .Any(p => p.World.RowId == TellTarget.World && string.Equals(p.PlayerName, TellTarget.Name, StringComparison.OrdinalIgnoreCase));
        }
        if (Channel == InputChannel.Tell && TellTarget.IsSet())
        {
            if (!message.Code.IsPlayerMessage())
                return false;

            if (TellTarget.ContentId == 0)
            {
                var target = TellTarget.Empty();
                foreach (var payload in new ReadOnlySeString(message.SenderSource.Encode()))
                {
                    if (target.FromCharacterLink(payload))
                        break; // Character link found
                }

                if (target.CompareNames(TellTarget))
                    TellTarget.ContentId = message.ContentId;
            }

            return message.MatchTellTarget(TellTarget, AllSenderMessages);
        }

        return message.Matches(SelectedChannels, ExtraChatAll, ExtraChatChannels);
    }

    public void AddMessage(Message message, bool unread = true) => TryAddLiveMessage(message, unread);

    internal bool TryAddLiveMessage(Message message, bool unread, Func<bool>? stillCurrent = null)
    {
        if (!Messages.TryAddPrune(message, MessageManager.MessageDisplayLimit, stillCurrent)) return false;
        if (!unread) return true;

        if (stillCurrent != null && !stillCurrent()) return false;
        NoteUnread();
        if (message.Matches(Plugin.Config.InactivityHideChannelsV2, Plugin.Config.InactivityHideExtraChatAll, Plugin.Config.InactivityHideExtraChatChannels))
            LastActivity = Environment.TickCount64;
        return true;
    }

    internal void NoteUnread()
    {
        Volatile.Write(ref BeaconLastUnreadAt, Environment.TickCount64);
        Interlocked.Increment(ref Unread);
    }

    public void Clear()
        => Messages.Clear();

    public Tab Clone()
    {
        return new Tab
        {
            Name = Name,
            SelectedChannels = SelectedChannels.ToDictionary(pair => pair.Key, pair => pair.Value),
            ExtraChatAll = ExtraChatAll,
            ExtraChatChannels = ExtraChatChannels.ToHashSet(),
            UnreadMode = UnreadMode,
            UnhideOnActivity = UnhideOnActivity,
            Unread = Unread,
            BeaconLastUnreadAt = Volatile.Read(ref BeaconLastUnreadAt),
            LastActivity = LastActivity,
            DisplayTimestamp = DisplayTimestamp,
            Channel = Channel,
            PopOut = PopOut,
            IndependentOpacity = IndependentOpacity,
            Opacity = Opacity,
            Identifier = Identifier,
            InputDisabled = InputDisabled,
            SupportsInput = SupportsInput,
            CurrentChannel = CurrentChannel.Clone(),
            CanMove = CanMove,
            CanResize = CanResize,
            IndependentHide = IndependentHide,
            HideDuringCutscenes = HideDuringCutscenes,
            HideWhenNotLoggedIn = HideWhenNotLoggedIn,
            HideWhenUiHidden = HideWhenUiHidden,
            HideInLoadingScreens = HideInLoadingScreens,
            HideInBattle = HideInBattle,
            HideWhenInactive = HideWhenInactive,
            IsTempTab = IsTempTab,
            BeaconConversation = BeaconConversation,
            BeaconKeepConversationDocked = BeaconKeepConversationDocked,
            AllSenderMessages = AllSenderMessages,
            TellTarget = TellTarget.Clone(),
        };
    }

    /// <summary>
    /// MessageList provides an ordered list of messages with duplicate ID
    /// tracking, sorting and mutex protection.
    /// </summary>
    public class MessageList
    {
        private readonly SemaphoreSlim LockSlim = new(1, 1);

        private readonly List<Message> Messages;
        private readonly HashSet<Guid> TrackedMessageIds;

        public MessageList()
        {
            Messages = [];
            TrackedMessageIds = [];
        }

        public MessageList(int initialCapacity)
        {
            Messages = new List<Message>(initialCapacity);
            TrackedMessageIds = new HashSet<Guid>(initialCapacity);
        }

        // Diagnostics only: never wait for a busy history writer or copy messages.
        internal bool TryGetDiagnosticCount(out int count)
        {
            count = 0;
            if (!LockSlim.Wait(0)) return false;
            try { count = Messages.Count; return true; }
            finally { LockSlim.Release(); }
        }

        public void AddPrune(Message message, int max) => TryAddPrune(message, max);

        public bool TryAddPrune(Message message, int max, Func<bool>? stillCurrent = null)
        {
            LockSlim.Wait(-1);
            try
            {
                if (stillCurrent != null && !stillCurrent()) return false;
                if (TrackedMessageIds.Contains(message.Id)) return false;
                // Live arrivals can race history loads. Keep chronological
                // order without sorting the entire list for ordinary arrivals.
                if (Messages.Count == 0 || CompareMessages(Messages[^1], message) <= 0)
                    AddLocked(message);
                else
                {
                    int index = Messages.BinarySearch(message, Comparer<Message>.Create(CompareMessages));
                    Messages.Insert(index < 0 ? ~index : index, message);
                    TrackedMessageIds.Add(message.Id);
                }
                PruneMaxLocked(max);
                return true;
            }
            finally
            {
                LockSlim.Release();
            }
        }

        public void AddSortPrune(IEnumerable<Message> messages, int max, Func<bool>? stillCurrent = null)
        {
            LockSlim.Wait(-1);
            try
            {
                // Validate after acquiring the list lock. A clear either
                // follows this merge and removes it, or invalidates it first.
                if (stillCurrent != null && !stillCurrent()) return;
                foreach (var message in messages)
                    AddLocked(message);

                SortLocked();
                PruneMaxLocked(max);
            }
            finally
            {
                LockSlim.Release();
            }
        }

        private void AddLocked(Message message)
        {
            if (TrackedMessageIds.Contains(message.Id))
                return;

            Messages.Add(message);
            TrackedMessageIds.Add(message.Id);
        }

        public void Clear()
        {
            LockSlim.Wait(-1);
            try
            {
                Messages.Clear();
                TrackedMessageIds.Clear();
            }
            finally
            {
                LockSlim.Release();
            }
        }

        private static int CompareMessages(Message a, Message b) =>
            RegressionPolicy.CompareHistory(a.Date, a.Id, b.Date, b.Id);

        private void SortLocked()
        {
            Messages.Sort(CompareMessages);
        }

        private void PruneMaxLocked(int max)
        {
            int remove = RegressionPolicy.PruneCount(Messages.Count, max);
            if (remove == 0) return;
            for (int i = 0; i < remove; i++)
                TrackedMessageIds.Remove(Messages[i].Id);
            Messages.RemoveRange(0, remove);
        }

        /// <summary>
        /// Returns an array copy of the message list for usage outside of main thread
        /// </summary>
        public async Task<Message[]> GetCopy(int millisecondsTimeout = -1)
        {
            if (!await LockSlim.WaitAsync(millisecondsTimeout).ConfigureAwait(false))
                throw new TimeoutException("Message list busy");
            try
            {
                return Messages.ToArray();
            }
            finally
            {
                LockSlim.Release();
            }
        }

        /// <summary>
        /// GetReadOnly returns a read-only list of messages while holding a
        /// reader lock. The list should be used with a using statement.
        /// </summary>
        public RLockedMessageList GetReadOnly(int millisecondsTimeout = -1)
        {
            if (!LockSlim.Wait(millisecondsTimeout)) throw new ApplicationException("Message list busy");
            return new RLockedMessageList(LockSlim, Messages);
        }

        public class RLockedMessageList(SemaphoreSlim lockSlim, List<Message> messages) : IReadOnlyList<Message>, IDisposable
        {
            private int released;
            public IEnumerator<Message> GetEnumerator()
            {
                return messages.GetEnumerator();
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }

            public int Count => messages.Count;

            public Message this[int index] => messages[index];

            public void Dispose()
            {
                if (Interlocked.Exchange(ref released, 1) == 0) lockSlim.Release();
            }
        }
    }
}

public class UsedChannel
{
    public InputChannel Channel = InputChannel.Invalid;
    public List<Chunk> Name = [];
    public TellTarget? TellTarget;

    public bool UseTempChannel;
    public InputChannel TempChannel = InputChannel.Invalid;
    public TellTarget? TempTellTarget;

    public void ResetTempChannel()
    {
        UseTempChannel = false;
        TempTellTarget = null;
        TempChannel = InputChannel.Invalid;
    }

    public void SetChannel(InputChannel channel)
    {
        Channel = channel;
        Name = [];
        if (channel != InputChannel.Tell) TellTarget = null;
    }

    public UsedChannel Clone()
    {
        return new UsedChannel
        {
            Channel = Channel,
            Name = Name,
            TellTarget = TellTarget?.Clone(),

            UseTempChannel = UseTempChannel,
            TempChannel = TempChannel,
            TempTellTarget = TempTellTarget?.Clone(),
        };
    }
}

[Serializable]
public enum PreviewPosition
{
    None,
    Inside,
    Top,
    Bottom,
    Tooltip,
}

public static class PreviewPositionExt
{
    public static string Name(this PreviewPosition position) => position switch
    {
        PreviewPosition.None => Language.Options_Preview_None,
        PreviewPosition.Inside => Language.Options_Preview_Inside,
        PreviewPosition.Top => Language.Options_Preview_Top,
        PreviewPosition.Bottom => Language.Options_Preview_Bottom,
        PreviewPosition.Tooltip => Language.Options_Preview_Tooltip,
        _ => throw new ArgumentOutOfRangeException(nameof(position), position, null),
    };
}

[Serializable]
public enum CommandHelpSide
{
    None,
    Left,
    Right,
}

public static class CommandHelpSideExt
{
    public static string Name(this CommandHelpSide side) => side switch
    {
        CommandHelpSide.None => Language.CommandHelpSide_None,
        CommandHelpSide.Left => Language.CommandHelpSide_Left,
        CommandHelpSide.Right => Language.CommandHelpSide_Right,
        _ => throw new ArgumentOutOfRangeException(nameof(side), side, null),
    };
}

[Serializable]
public enum KeybindMode
{
    Flexible,
    Strict,
}

public static class KeybindModeExt
{
    public static string Name(this KeybindMode mode) => mode switch
    {
        KeybindMode.Flexible => Language.KeybindMode_Flexible_Name,
        KeybindMode.Strict => Language.KeybindMode_Strict_Name,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static string? Tooltip(this KeybindMode mode) => mode switch
    {
        KeybindMode.Flexible => Language.KeybindMode_Flexible_Tooltip,
        KeybindMode.Strict => Language.KeybindMode_Strict_Tooltip,
        _ => null,
    };
}

[Serializable]
public enum LanguageOverride
{
    None,
    ChineseSimplified,
    ChineseTraditional,
    Dutch,
    English,
    French,
    German,
    Greek,

    // Italian,
    Japanese,

    // Korean,
    // Norwegian,
    PortugueseBrazil,
    Romanian,
    Russian,
    Spanish,
    Swedish,
}

public static class LanguageOverrideExt
{
    public static string Name(this LanguageOverride mode) => mode switch
    {
        LanguageOverride.None => Language.LanguageOverride_None,
        LanguageOverride.ChineseSimplified => "简体中文",
        LanguageOverride.ChineseTraditional => "繁體中文",
        LanguageOverride.Dutch => "Nederlands",
        LanguageOverride.English => "English",
        LanguageOverride.French => "Français",
        LanguageOverride.German => "Deutsch",
        LanguageOverride.Greek => "Ελληνικά",
        // LanguageOverride.Italian => "Italiano",
        LanguageOverride.Japanese => "日本語",
        // LanguageOverride.Korean => "한국어 (Korean)",
        // LanguageOverride.Norwegian => "Norsk",
        LanguageOverride.PortugueseBrazil => "Português do Brasil",
        LanguageOverride.Romanian => "Română",
        LanguageOverride.Russian => "Русский",
        LanguageOverride.Spanish => "Español",
        LanguageOverride.Swedish => "Svenska",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static string Code(this LanguageOverride mode) => mode switch
    {
        LanguageOverride.None => "",
        LanguageOverride.ChineseSimplified => "zh-hans",
        LanguageOverride.ChineseTraditional => "zh-hant",
        LanguageOverride.Dutch => "nl",
        LanguageOverride.English => "en",
        LanguageOverride.French => "fr",
        LanguageOverride.German => "de",
        LanguageOverride.Greek => "el",
        // LanguageOverride.Italian => "it",
        LanguageOverride.Japanese => "ja",
        // LanguageOverride.Korean => "ko",
        // LanguageOverride.Norwegian => "no",
        LanguageOverride.PortugueseBrazil => "pt-br",
        LanguageOverride.Romanian => "ro",
        LanguageOverride.Russian => "ru",
        LanguageOverride.Spanish => "es",
        LanguageOverride.Swedish => "sv",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };
}

[Serializable]
[Flags]
public enum ExtraGlyphRanges
{
    ChineseFull = 1 << 0,
    ChineseSimplifiedCommon = 1 << 1,
    Cyrillic = 1 << 2,
    Japanese = 1 << 3,
    Korean = 1 << 4,
    Thai = 1 << 5,
    Vietnamese = 1 << 6,
}

public static class ExtraGlyphRangesExt
{
    public static string Name(this ExtraGlyphRanges ranges) => ranges switch
    {
        ExtraGlyphRanges.ChineseFull => Language.ExtraGlyphRanges_ChineseFull_Name,
        ExtraGlyphRanges.ChineseSimplifiedCommon => Language.ExtraGlyphRanges_ChineseSimplifiedCommon_Name,
        ExtraGlyphRanges.Cyrillic => Language.ExtraGlyphRanges_Cyrillic_Name,
        ExtraGlyphRanges.Japanese => Language.ExtraGlyphRanges_Japanese_Name,
        ExtraGlyphRanges.Korean => Language.ExtraGlyphRanges_Korean_Name,
        ExtraGlyphRanges.Thai => Language.ExtraGlyphRanges_Thai_Name,
        ExtraGlyphRanges.Vietnamese => Language.ExtraGlyphRanges_Vietnamese_Name,
        _ => throw new ArgumentOutOfRangeException(nameof(ranges), ranges, null),
    };

    public static unsafe nint Range(this ExtraGlyphRanges ranges) => ranges switch
    {
        ExtraGlyphRanges.ChineseFull => (nint)ImGui.GetIO().Fonts.GetGlyphRangesChineseFull(),
        ExtraGlyphRanges.ChineseSimplifiedCommon => (nint)ImGui.GetIO().Fonts.GetGlyphRangesChineseSimplifiedCommon(),
        ExtraGlyphRanges.Cyrillic => (nint)ImGui.GetIO().Fonts.GetGlyphRangesCyrillic(),
        ExtraGlyphRanges.Japanese => (nint)ImGui.GetIO().Fonts.GetGlyphRangesJapanese(),
        ExtraGlyphRanges.Korean => (nint)ImGui.GetIO().Fonts.GetGlyphRangesKorean(),
        ExtraGlyphRanges.Thai => (nint)ImGui.GetIO().Fonts.GetGlyphRangesThai(),
        ExtraGlyphRanges.Vietnamese => (nint)ImGui.GetIO().Fonts.GetGlyphRangesVietnamese(),
        _ => throw new ArgumentOutOfRangeException(nameof(ranges), ranges, null),
    };
}
