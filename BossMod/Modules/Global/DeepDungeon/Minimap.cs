using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using static FFXIVClientStructs.FFXIV.Client.Game.InstanceContent.InstanceContentDeepDungeon;

namespace BossMod.Global.DeepDungeon;

/// <summary>已經在 <c>ObjectTable</c> 裡看到實體、而且問得出格內位置的一個寶箱。</summary>
/// <param name="Room">房號 0..24。</param>
/// <param name="Slot">寶箱型別槽，見 <see cref="Minimap.ChestSlot"/>。</param>
/// <param name="CellOffset">
/// 相對於<b>格子中心</b>的像素偏移，已經夾在格子範圍內。
/// 📌 換算在 <see cref="AutoClear"/> 那邊做完 —— Minimap 不碰世界座標，
/// 也就不必知道那份座標是哪個服的、有沒有過校驗。
/// </param>
/// <param name="World">世界座標（X,Z），只給雷達的世界座標視圖用。</param>
public readonly record struct ChestSpot(int Room, int Slot, Vector2 CellOffset, Vector2 World);

/// <summary>
/// 一個埋藏寶藏標記的把握程度。
/// </summary>
/// <remarks>
/// 📌 兩態的畫法照 PalacePal 的慣例走「空心→實心」而不是換顏色，
/// 這樣在不看圖例的情況下也讀得出哪一個比較「實」。
/// <para>
/// 🔴🔴 <b>不要再加回「PalacePal 資料庫記載」那一態</b>（使用者裁決移除）。
/// PalacePal 的寶藏資料庫是<b>整座深牢跨樓層的聯集</b>，套到單一樓層的 25 格小地圖上
/// 幾乎格格都會命中——那不是資訊而是噪音，還會把真正有實體的那幾格淹掉；
/// 而且 PalacePal 本身就會畫自己的世界標記，BMR 再畫一份是雙份。
/// </para>
/// <para>
/// 📌 剩下這兩態的來源都是<b>遊戲自己放在那裡的事件物件</b>，是真值不是預測，所以照舊。
/// PalacePal 的<b>陷阱</b>資料也照舊使用——那一份餵的是迴避決策，有真實價值。
/// </para>
/// </remarks>
public enum HoardKind
{
    /// <summary>遊戲把埋藏處的事件物件放在那裡了（還埋著，遊戲裡看不見）。</summary>
    Buried,
    /// <summary>已現形、可以直接互動的「埋藏的寶藏」。</summary>
    Revealed
}

/// <summary>小地圖上的一個埋藏寶藏標記。</summary>
/// <param name="Room">房號 0..24。</param>
/// <param name="CellOffset">相對於格子中心的像素偏移，換算方式與 <see cref="ChestSpot"/> 完全相同。</param>
/// <param name="Kind">把握程度，見 <see cref="HoardKind"/>。</param>
public readonly record struct HoardSpot(int Room, Vector2 CellOffset, HoardKind Kind, Vector2 World);

/// <summary>一隻怪和你的關係，只取自 WorldState 的當幀值。</summary>
public enum MobEngagement : byte
{
    Idle,
    InCombat,
    TargetingYou,
}

/// <summary>小地圖上的一隻怪。換算與 <see cref="ChestSpot"/> 相同；<paramref name="Approximate"/>＝實際位置超出格子、被夾到邊上。</summary>
/// <param name="DetectRadius">偵測範圍半徑（碼，含怪的 hitbox）；0＝不畫（已進戰鬥）。視覺怪是面向扇形，其餘是圓。</param>
/// <param name="NearRadius">視覺怪近距加寬扇形的半徑（含 hitbox，≤ <paramref name="DetectRadius"/>）；0＝不加寬。</param>
/// <param name="NearHalfAngleRad">近距加寬扇形的半角（弧度）。</param>
public readonly record struct MobSpot(int Room, Vector2 CellOffset, bool Approximate, MobAggroKind? Aggro, MobEngagement Engagement, float FacingRad, string Name, Vector2 World, float DetectRadius = 0f, float NearRadius = 0f, float NearHalfAngleRad = 0f);

/// <summary>雷達上的世界座標點：石塚（<see cref="Flag"/>＝再生）或全景照出的陷阱。</summary>
public readonly record struct RadarSpot(Vector2 World, uint Oid, bool Flag);

/// <summary>雷達地形有沒有依本層實際連通裁剪。</summary>
public enum RadarConnectivity : byte
{
    Off,
    /// <summary>已裁剪：只畫連得到的通道。</summary>
    Applied,
    /// <summary>大廳層沒有內牆，不必裁。</summary>
    Hall,
    /// <summary>房間旗標還沒讀到，畫全部通道。</summary>
    NoRoomFlags,
    /// <summary>連通資料與障礙圖對不上（log 有一行），畫全部通道。</summary>
    Mismatch,
}

/// <summary>雷達這一幀能不能用地形畫；不是 <see cref="Ready"/> 就退回房間格子畫法。</summary>
public enum RadarTerrainStatus : byte
{
    /// <summary>雷達沒開，沒去查。</summary>
    Off,
    Ready,
    /// <summary>這個副本／版面沒有障礙圖，或本人不在任何一張的範圍裡。</summary>
    NoMap,
    /// <summary>障礙圖的解析度不是 0.5 碼。</summary>
    WrongResolution,
    /// <summary>建貼圖失敗（log 有 Warning）；同一張圖這一層不再重試。</summary>
    Failed,
}

/// <summary>
/// 小地圖的精細圖層資料（本人位置、怪、走過的路與看過的範圍），由 <see cref="AutoClear"/> 每幀就地重填。
/// </summary>
/// <remarks>
/// 只存值與受管理字串，不存 <see cref="Actor"/> 或任何原生指標。
/// <see cref="Valid"/> 為假＝本層房間座標沒過校驗，下面的資料一律不可用。
/// </remarks>
public sealed class MinimapOverlay(int trailCapacity)
{
    public bool Valid;
    public bool PlayerPlaced;
    public int PlayerRoom;
    public Vector2 PlayerOffset;
    public readonly List<MobSpot> Mobs = [];

    /// <summary>走過的路的網格像素；放不上地圖的點是 NaN（繪製端當斷點）。</summary>
    public readonly Vector2[] TrailGrid = new Vector2[trailCapacity];
    public readonly bool[] TrailBreak = new bool[trailCapacity];
    public int TrailCount;
    public readonly FogGrid Fog = new();

    // ── 雷達的世界座標視圖用（只在 Valid 時有意義）──
    public Vector2 PlayerWorld;
    /// <summary>房間中心的世界座標（X,Z）；不知道的是 NaN。</summary>
    public readonly Vector2[] RoomCentersWorld = new Vector2[DeepDungeonState.NumRooms];
    public float RoomTolerance;
    /// <summary>本層走過的路（世界座標）；擁有者是 <see cref="AutoClear"/>，這裡只讀。</summary>
    public TrailRecorder? Trail;

    public RadarTerrainStatus TerrainStatus;
    /// <summary>擁有者是 <see cref="AutoClear"/>（換層、換圖、卸載時釋放）；這裡只借用，不可 Dispose。</summary>
    public Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? TerrainTexture;
    /// <summary>貼圖左上角的世界座標（X,Z）與涵蓋的碼數。</summary>
    public Vector2 TerrainOrigin, TerrainSize;
    /// <summary>null＝整張都畫；否則只畫看過的格子。</summary>
    public TerrainRevealMask? TerrainReveal;
    public RadarConnectivity TerrainConnectivity;

    /// <summary>本層看過的傳送／再生石塚（換層清空）。</summary>
    public readonly List<RadarSpot> Cairns = [];
    /// <summary>本層全景照出的陷阱（換層清空）。</summary>
    public readonly List<RadarSpot> Traps = [];
    /// <summary>本層踩過的陷阱位置，每幀照抄。</summary>
    public readonly List<Vector2> SpentTraps = [];
}

/// <param name="ChestSpots">
/// 已找到實體位置的寶箱。<b>null＝這一層的房間座標校驗沒過</b>
/// （硬編座標對不上，無法把實體歸屬到房間），此時全部寶箱一律畫成「地圖說有、位置不明」。
/// </param>
/// <param name="RoomEnemies">
/// 每個房間目前偵測到幾隻活著的敵人；null＝功能關閉或本層無法判定。
/// 🔴 <b>元素是 0 的意思是「現在偵測不到」，不是「已經清空」</b>——遠處房間的怪根本不在
/// <c>ObjectTable</c> 裡。因此這裡只畫正向標記，沒有數字的格子<b>不做任何宣稱</b>。
/// </param>
/// <param name="HoardSpots">
/// 埋藏的寶藏。<b>null＝功能關閉、或這一層的房間座標校驗沒過</b>（後者由 <see cref="AutoClear"/>
/// 另外印一行說明，因為那時世界疊加層還是照畫）。
/// </param>
/// <param name="ChestSeen">
/// 「本層每一格每一型別最多同時看過幾個寶箱」的累積值，由 <see cref="AutoClear"/> 維護；
/// null＝退回只看當幀（舊行為）。
/// <para>
/// 🔴 <b>存在的理由</b>：遊戲的 <c>Chests[]</c> 陣列<b>不是本層的完整清單</b>，
/// 內容會隨著本人走動而縮甚至整個清空。
/// 直接畫當幀清單＝寶箱標記會在小地圖上<b>閃爍甚至完全消失</b>。
/// </para>
/// <para>
/// ⚠️ 代價：開過的箱如果沒能歸屬到房間（<see cref="MinimapGeometry.OpenedChestRoom"/> 回 -1），
/// 標記會殘留到換層。這是刻意取捨——<b>殘留一個開過的標記可以接受，該有的箱消失不行</b>。
/// </para>
/// </param>
/// <param name="Overlay">精細圖層；null 或 <see cref="MinimapOverlay.Valid"/> 為假＝只畫以前那些（玩家箭頭回到房間正中）。</param>
/// <param name="ChestOpened">本層每一格每一型別開過幾個（索引同 <paramref name="ChestSeen"/>）；從 <paramref name="ChestSeen"/> 扣掉後才算「地圖上有」。</param>
public sealed record class Minimap(DeepDungeonState State, Actor Player, int CurrentDestination, AutoDDConfig Config, IReadOnlyList<ChestSpot>? ChestSpots, IReadOnlyList<int>? RoomEnemies, IReadOnlyList<HoardSpot>? HoardSpots, IReadOnlyList<int>? ChestSeen = null, MinimapOverlay? Overlay = null, IReadOnlyList<int>? ChestOpened = null)
{
    enum IconID : uint
    {
        ReturnClosed = 60905,
        ReturnOpen = 60906,
        PassageClosed = 60907,
        PassageOpen = 60908,
        ChestBronze = 60911,
        ChestSilver = 60912,
        ChestGold = 60913,
    }

    /// <summary>寶箱型別的槽位數：0..2 對應遊戲的 ChestType 1..3（銅／銀／金），3 是未知型別。</summary>
    public const int ChestTypeSlots = 4;

    /// <summary>一個房間格子的邊長（像素）。</summary>
    public const float CellPixels = MinimapGeometry.CellPixels;

    /// <summary>格子中心到邊緣的像素距離。</summary>
    public const float CellHalfPixels = MinimapGeometry.CellHalfPixels;

    /// <summary>格內真實點位用的小圖示邊長。</summary>
    private const float SpotIconSize = 18f;

    /// <summary>未知型別的槽位。</summary>
    public const int UnknownChestSlot = 3;

    // 標記用色。刻意不沿用 Colors.* —— 那些是使用者可調的語意色（陷阱、危險…），
    // 借來當「不知道」會在使用者改色之後變成謊話。
    // NecroLens 風格基準：有外框、不疊顏色。
    private const uint ColorConfirmedOutline = 0xFFFFFFFFu; // 白框＝已看到實體
    private const uint ColorUnknown = 0xFFB4B4B4u;          // 灰＝不知道（不要用警示色，這不是錯誤）
    private const uint ColorCount = 0xFFFFFFFFu;
    private const uint ColorCountShadow = 0xFF000000u;

    // 埋藏的寶藏。ABGR：R=0x30 G=0xE0 B=0xF0 ＝青色，與 AutoClear 的世界疊加層同一個值，
    // 也與 PalacePal 的埋藏寶藏預設色同一系 —— 三個地方看起來要是同一件事。
    private const uint ColorHoard = 0xFFF0E030u;

    /// <summary>埋藏寶藏菱形標記的半徑（像素）。刻意比寶箱圖示（18px 見方）小一點，避免搶掉寶箱。</summary>
    private const float HoardMarkerRadius = 7f;

    // 敵人數。ABGR：淡紅＝通道石還沒開（找剩下的怪最有價值時），灰＝已經開了（淡化避免噪音）。
    // 只用在文字上，不疊在格子底圖上 —— 維持 NecroLens 的「不疊顏色」語彙。
    private const uint ColorEnemyCount = 0xFF6E6EFFu;
    private const uint ColorEnemyCountDim = 0xFF9A9A9Au;

    // 怪的仇恨型別色（ABGR）。聽覺沿用 NecroLens 的洋紅；NecroLens 視覺與接近同一個紅，這裡要分開所以視覺改橘、另加面向短線。
    private const uint ColorMobSight = 0xFF2E8CFFu;
    private const uint ColorMobProximity = 0xFF3C3CE8u;
    private const uint ColorMobSound = 0xFFFF3CFFu;
    private const uint ColorMobRing = 0xFFFFFFFFu;
    private const uint ColorShadow = 0xC0000000u;
    private const uint ColorTrail = 0xFF90E090u;
    private const uint ColorFog = 0x2CFFFFFFu;
    private const uint ColorRadarBackground = 0xFF141414u;
    private const uint ColorRadarBorder = 0xFF6E6E6Eu;

    /// <summary>位置不確定的房間層級標示（沒在物件表看過的石塚）的淡色。</summary>
    private const uint ColorRoomLevelFaint = 0x73FFFFFFu;

    // 本人標記（ABGR）：自己畫的水滴，淡天藍填色＋白框＋深色外圈。遊戲貼圖是半透明灰藍，貼圖色調只能相乘調暗，疊在灰色地形上看不見。
    private const uint ColorPlayerFill = 0xCCFFE6A0u;
    private const uint ColorPlayerOutline = 0xFFFFFFFFu;
    private const uint ColorPlayerRim = 0xD0000000u;
    private const uint ColorPlayerDot = 0xFF301010u;

    // 未啟用石塚的外圈：暗藍圖在深色地形上看不清，只畫淺藍邊線＋深色外暈、不填色（填色會蓋住地形與重疊的寶箱）；
    // 淺藍和灰色牆線分得開。已啟用的發光圖不加圈，兩態一眼分得出。
    private const uint ColorCairnClosedRing = 0xE6F0D2AAu;
    private const uint ColorCairnClosedHalo = 0xC0000000u;

    /// <summary>陷阱菱形半徑、雷達上石塚圖示邊長（出廠字級下的像素）。</summary>
    private const float TrapMarkerRadius = 5f, CairnIconSize = 24f;

    /// <summary>怪點半徑（出廠字級下的像素）。與格子一起乘字級倍率，點和房間的比例不隨字級改變。</summary>
    private const float MobRadius = 4f;

    /// <summary>「看過的範圍」以走過的路為中心往外亮多遠（碼）。</summary>
    public const float FogRevealYalms = 10f;

    /// <summary>
    /// 把遊戲的 <c>DeepDungeonChestInfo.ChestType</c> 轉成計數陣列的槽位。
    /// </summary>
    /// <remarks>
    /// ⚠️ 「型別 1／2／3 ＝ 銅／銀／金」是沿用本檔原本的假設（原碼寫 <c>1 &lt;&lt; (Type - 1)</c>）。
    /// 遊戲結構裡沒有列舉可對照，這個對應**沒有離線證據**。
    /// 落在 1..3 以外的值一律進未知槽並畫成問號，<b>不靜默丟掉</b>——
    /// 真的冒出新型別時要在格子上看得見，而不是少畫一個寶箱。
    /// </remarks>
    public static int ChestSlot(int type) => type >= 1 && type <= 3 ? type - 1 : UnknownChestSlot;

    /// <summary>
    /// 把遊戲<b>當幀</b>的寶箱清單累加進 <paramref name="counts"/>（索引＝房號×<see cref="ChestTypeSlots"/>＋槽位）。
    /// </summary>
    /// <remarks>
    /// 🔴 條件不能寫成 <c>c.Room &gt; 0</c>：**0 是合法房號**（房號＝5×row+col 的線性格號 0..24），
    /// 那樣左上角那一格的寶箱永遠不顯示。
    /// 空槽是 <c>{ChestType=0, RoomIndex=0xFF}</c>，0xFF 走 <c>WorldStateGameSync</c> 的
    /// <c>SanitizeDeepDungeonRoom</c> 會變成 0 —— 擋掉空槽的是 <c>c.Type &gt; 0</c>，不是房號。
    /// <para>📌 不清空 <paramref name="counts"/>，清空與否由呼叫端決定。</para>
    /// </remarks>
    public static void CountChests(DeepDungeonState state, int[] counts)
    {
        var lenC = state.Chests.Length;
        for (var i = 0; i < lenC; ++i)
        {
            ref readonly var c = ref state.Chests[i];
            if (c.Room < DeepDungeonState.NumRooms && c.Type > 0)
                ++counts[c.Room * ChestTypeSlots + ChestSlot(c.Type)];
        }
    }

    // Draw 每幀重填的兩張計數表（只在主執行緒的繪製裡用）；_diag* 指向它們，FormatChestDiagnostic 只在同一幀 Draw 之後讀
    private static readonly int[] _chestCountsScratch = new int[DeepDungeonState.NumRooms * ChestTypeSlots];
    private static readonly int[] _locatedScratch = new int[DeepDungeonState.NumRooms * ChestTypeSlots];
    private static readonly int[] _openedScratch = new int[DeepDungeonState.NumRooms * ChestTypeSlots];

    /// <summary>最後一次 <see cref="Draw"/> 算出來的「地圖說這一格這一型別有幾個」；null＝還沒畫過。</summary>
    private int[]? _diagChestCounts;

    /// <summary>最後一次 <see cref="Draw"/> 算出來的「其中已經在 <c>ObjectTable</c> 看到實體的有幾個」。</summary>
    private int[]? _diagLocated;

    /// <summary>
    /// 寶箱繪製決策的內容簽章，供呼叫端節流用（值變了才值得再印一行 log）。
    /// </summary>
    /// <remarks>
    /// 🔴 刻意<b>不</b>把格內像素位置算進去——那個每幀都在動，混進來會讓節流失效變成每幀刷 log。
    /// </remarks>
    public ulong ChestDiagSignature { get; private set; }

    /// <summary>
    ///
    /// </summary>
    /// <returns>Integer index of the room the user clicked on.</returns>
    public int Draw()
    {
        // 每間房、每種型別各有幾個寶箱。
        // 🔴 用計數而不是位元 OR：OR 會把「同一間房兩個銅寶箱」壓成同一個位元，格子上永遠只看得到一個。
        // 🔴 有 ChestSeen 就用累積值，因為遊戲的當幀清單會縮／清空（理由見 ChestSeen 的說明）。
        var chestCounts = _chestCountsScratch;
        Array.Clear(chestCounts);
        if (ChestSeen != null)
        {
            var n = Math.Min(ChestSeen.Count, chestCounts.Length);
            for (var i = 0; i < n; ++i)
                chestCounts[i] = ChestSeen[i];
        }
        else
        {
            CountChests(State, chestCounts);
        }
        var opened = _openedScratch;
        Array.Clear(opened);
        if (ChestOpened != null)
        {
            var n = Math.Min(ChestOpened.Count, chestCounts.Length);
            for (var i = 0; i < n; ++i)
            {
                opened[i] = Math.Min(ChestOpened[i], chestCounts[i]);
                chestCounts[i] = MinimapGeometry.ChestsNotOpened(chestCounts[i], ChestOpened[i]);
            }
        }

        // 已經找到實體位置的，逐間逐型別數一次；上排的摘要只畫「還沒找到」的那些
        var located = _locatedScratch;
        Array.Clear(located);
        if (ChestSpots != null)
        {
            var lenS = ChestSpots.Count;
            for (var i = 0; i < lenS; ++i)
            {
                var s = ChestSpots[i];
                if ((uint)s.Room < DeepDungeonState.NumRooms && (uint)s.Slot < ChestTypeSlots)
                    ++located[s.Room * ChestTypeSlots + s.Slot];
            }
        }

        // ── 儀器：把「這一幀算出來要畫什麼」留給呼叫端寫進 log ──────────────────
        // 🔴 這裡交出去的是**下面繪製迴圈真的會讀的那兩個陣列本身**，不是另外重算一份。
        //    重算一份只能證明「重算的碼跟原碼一樣」，證明不了繪製端看到的是什麼。
        // 📌 這裡只算簽章、不組字串：Draw() 每幀都跑，字串由呼叫端在簽章變了時才組。
        _diagChestCounts = chestCounts;
        _diagLocated = located;
        ChestDiagSignature = ComputeChestDiagSignature(chestCounts, located);

        var lenP = State.Party.Length;
        DeepDungeonState.PartyMember player = default;
        for (var i = 0; i < lenP; ++i)
        {
            ref readonly var p = ref State.Party[i];
            if (p.EntityId == Player.InstanceID)
            {
                player = p;
                break;
            }
        }
        var playerCell = player.Room;

        using var _ = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2());

        var roomsTex = Service.Texture.GetFromGame("ui/uld/DeepDungeonNaviMap_Rooms_hr1.tex").GetWrapOrEmpty();
        var mapTex = Service.Texture.GetFromGame("ui/uld/DeepDungeonNaviMap_hr1.tex").GetWrapOrEmpty();
        var passageTex = Service.Texture.GetFromGameIcon(new((uint)(State.PassageActive ? IconID.PassageOpen : IconID.PassageClosed))).GetWrapOrEmpty();
        var returnTex = Service.Texture.GetFromGameIcon(new((uint)(State.ReturnActive ? IconID.ReturnOpen : IconID.ReturnClosed))).GetWrapOrEmpty();
        var bronzeTex = Service.Texture.GetFromGameIcon(new((uint)IconID.ChestBronze)).GetWrapOrEmpty();
        var silverTex = Service.Texture.GetFromGameIcon(new((uint)IconID.ChestSilver)).GetWrapOrEmpty();
        var goldTex = Service.Texture.GetFromGameIcon(new((uint)IconID.ChestGold)).GetWrapOrEmpty();

        var overlay = Overlay is { Valid: true } o ? o : null;
        var playerPlaced = overlay is { PlayerPlaced: true };
        var playerGrid = playerPlaced ? MinimapGeometry.GridPoint(overlay!.PlayerRoom, overlay.PlayerOffset) : default;
        var radar = Config.MinimapRadar && playerPlaced;
        RadarUnavailable = Config.MinimapRadar && !playerPlaced;
        RadarActive = radar;
        var terrain = radar && overlay!.TerrainStatus == RadarTerrainStatus.Ready && overlay.TerrainTexture != null;
        RadarTerrainFallback = radar && !terrain ? overlay!.TerrainStatus : RadarTerrainStatus.Off;
        var origin = ImGui.GetCursorScreenPos();
        var px = MinimapGeometry.PixelScale(ImGui.GetFontSize());
        View = terrain ? RadarWorldView(origin, overlay!, px)
            : radar ? MinimapView.Radar(origin, playerGrid, Config.MinimapRadarRooms, px)
            : MinimapView.Whole(origin, px);

        var tex = new Textures(roomsTex, mapTex, passageTex, returnTex, bronzeTex, silverTex, goldTex, State.PassageActive, State.ReturnActive);
        return terrain ? DrawRadarWorld(tex, chestCounts, located, playerCell, overlay!)
            : radar ? DrawRadar(tex, chestCounts, located, playerCell, overlay!, playerGrid)
            : DrawWhole(tex, chestCounts, located, playerCell, overlay, playerPlaced && Config.MinimapPlayerPosition, playerGrid);
    }

    private MinimapView RadarWorldView(Vector2 origin, MinimapOverlay overlay, float px)
    {
        if (Config.MinimapRadarView == AutoDDConfig.RadarViewMode.WholeFloor)
        {
            Span<Vector2> centers = stackalloc Vector2[DeepDungeonState.NumRooms];
            for (var i = 0; i < centers.Length; ++i)
                centers[i] = State.Rooms[i] > 0 ? overlay.RoomCentersWorld[i] : new Vector2(float.NaN);
            if (MinimapGeometry.FloorBounds(centers, MinimapGeometry.RoomYalms * 0.5f, out var wmin, out var wmax))
                return MinimapView.FloorWorld(origin, wmin, wmax, Config.MinimapRadarRooms, px);
        }
        return MinimapView.RadarWorld(origin, overlay.PlayerWorld, Config.MinimapRadarRooms, px);
    }

    /// <summary>雷達開著、但這一幀沒用地形畫的原因（<see cref="RadarTerrainStatus.Off"/>＝沒有退回）；呼叫端據此印灰字。</summary>
    public RadarTerrainStatus RadarTerrainFallback { get; private set; }

    /// <summary>最後一次 <see cref="Draw"/> 用的網格→螢幕換算；別的圖層（試探埋藏點）要疊在同一張圖上就用它。</summary>
    public MinimapView View { get; private set; }

    /// <summary>設定開了雷達模式，但這一幀拿不到本人的格內位置，所以畫的是整張地圖。</summary>
    public bool RadarUnavailable { get; private set; }

    /// <summary>這一幀畫的是雷達（<see cref="View"/> 以本人為中心放大、只看得到一部分）。</summary>
    public bool RadarActive { get; private set; }

    private readonly record struct Textures(
        Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap Rooms,
        Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap Map,
        Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap Passage,
        Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap Return,
        Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap Bronze,
        Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap Silver,
        Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap Gold,
        bool PassageActive,
        bool ReturnActive);

    // 房間底圖在圖集裡的 UV；highlight＝每邊內縮 1px，留給目的地綠框
    private static (Vector2 Uv0, Vector2 Uv1) TileUv(int tile, bool highlight, float px)
    {
        var xoff = 0.0104f + (tile & 3) * 0.25f;
        var yoff = 0.0104f + tile / 4 * 0.25f;
        var xoffend = xoff + 0.2292f;
        var yoffend = yoff + 0.2292f;
        if (highlight)
        {
            var trim = 0.2292f / (88f * px);
            xoff += trim;
            yoff += trim;
            xoffend -= trim;
            yoffend -= trim;
        }
        return (new(xoff, yoff), new(xoffend, yoffend));
    }

    /// <summary>整張 5×5 地圖（原本的畫法）；精細圖層疊在房間底圖之上、標記之下。</summary>
    private int DrawWhole(in Textures tex, int[] chestCounts, int[] located, int playerCell, MinimapOverlay? overlay, bool precisePlayer, Vector2 playerGrid)
    {
        var dest = -1;
        var dl = ImGui.GetWindowDrawList();
        var px = View.Scale;

        // 三層：0 房間底圖、1 看過的範圍與走過的路、2 其餘標記。逐格畫的迴圈裡底圖和標記交錯，不分層就會被下一格的底圖蓋住。
        dl.ChannelsSplit(3);
        try
        {
            for (var i = 0; i < 25; ++i)
            {
                var highlight = CurrentDestination > 0 && CurrentDestination == i;

                var isValidDestination = State.Rooms[i] > 0;

                using var _1 = new IdScope($"room{i}");

                var pos = ImGui.GetCursorPos();
                var tile = (byte)State.Rooms[i] & 0xF;
                var (uv0, uv1) = TileUv(tile, highlight, px);

                dl.ChannelsSetCurrent(0);
                ImGui.SetCursorPos(pos);
                // 有綠框時 ImGui 1.88 的 Image 外擴固定 2px（框 1px），所以內圖是 88·px−2，格子總寬才剛好 88·px
                ImGui.Image(tex.Rooms.Handle, new(highlight ? CellPixels * px - 2f : CellPixels * px), uv0, uv1, tile > 0 ? new(1f) : new(0.6f), highlight ? new(0, 0.6f, 0, 1) : default);

                if (i == playerCell)
                {
                    isValidDestination = false;
                    ImGui.SetCursorPos(pos + new Vector2(12f * px));
                    ImGui.Image(tex.Map.Handle, new Vector2(64f * px), new Vector2(0.2424f, 0.4571f), new Vector2(0.4848f, 0.6857f));
                }
                dl.ChannelsSetCurrent(2);

                if (State.Rooms[i].HasFlag(RoomFlags.Passage))
                {
                    ImGui.SetCursorPos(pos + new Vector2(28f, 44f) * px);
                    DrawCairnIcon(dl, tex.Passage, tex.PassageActive, ImGui.GetCursorScreenPos(), 32f * px);
                }

                if (State.Rooms[i].HasFlag(RoomFlags.Return))
                {
                    ImGui.SetCursorPos(pos + new Vector2(28f, 44f) * px);
                    DrawCairnIcon(dl, tex.Return, tex.ReturnActive, ImGui.GetCursorScreenPos(), 32f * px);
                }

                ImGui.SetCursorPos(pos);
                var cellScreen = ImGui.GetCursorScreenPos();

                // ── 寶箱 ──────────────────────────────────────────────────────
                // 兩態（照 PalacePal 的慣例）：
                //   半透明 ＋ 角標問號 ＝ 遊戲的寶箱清單說這間有，但實體還沒串流進來 → 不知道確切位置
                //   實心 ＋ 白外框     ＝ ObjectTable 裡真的看到實體了
                // 🔴「不知道」本身必須在格子上看得見，不能只寫進 tooltip。
                DrawChests(i, cellScreen, px, chestCounts, located, tex);

                // ── 埋藏的寶藏 ────────────────────────────────────────────────
                // 刻意不走寶箱那條管線：它不在遊戲的深牢寶箱清單裡，混進去會讓
                // 「地圖說有幾個」與「看到幾個」對不起來（同一個理由寫在 ChestSlotForOID 上）。
                // 形狀也刻意用菱形而不是另一個方形圖示 —— 銅銀金三個已經都是方的了。
                var hoardTooltip = DrawHoards(i, cellScreen, px);

                // ── 房間裡的敵人數 ────────────────────────────────────────────
                // 🔴 只畫正向標記。沒有數字的格子**不代表清空了**（可能只是不在串流範圍內），
                //    所以絕不畫「0」，也不畫任何「這裡沒有」的記號 —— 那會是謊話。
                var enemies = DrawEnemyCount(i, cellScreen, px);

                if (i == playerCell && !precisePlayer)
                {
                    ImGui.SetCursorPos(pos + new Vector2(CellHalfPixels * px));
                    DrawPlayer(ImGui.GetCursorScreenPos(), Player.Rotation, Config.PlayerMarkerScale * px);
                }

                ImGui.SetCursorPos(pos);
                ImGui.Dummy(new(CellPixels * px));
                if (ImGui.IsItemHovered())
                {
                    var tip = RoomTooltip(i, chestCounts, located, hoardTooltip, enemies, isValidDestination, HoveredMobTooltip(overlay, ImGui.GetMousePos()));
                    if (isValidDestination)
                        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    if (tip != null)
                        ImGui.SetTooltip(tip);
                }
                if (isValidDestination && ImGui.IsItemClicked())
                    dest = i == CurrentDestination ? 0 : i;
                if (i % 5 < 4)
                    ImGui.SameLine();
            }

            if (overlay != null)
            {
                dl.ChannelsSetCurrent(1);
                DrawFogAndTrail(dl, overlay);
                dl.ChannelsSetCurrent(2);
                DrawMobs(dl, overlay);
            }
            if (precisePlayer)
                DrawPlayer(View.ToScreen(playerGrid), Player.Rotation, Config.PlayerMarkerScale * px);
        }
        finally
        {
            dl.ChannelsMerge();
        }

        return dest;
    }

    /// <summary>
    /// 雷達模式：以本人為中心放大，房間底圖、寶箱、埋藏寶藏、敵人數與精細圖層都走 <see cref="View"/> 換算。
    /// </summary>
    /// <remarks>
    /// 全部用繪圖清單畫、只佔一個與整張地圖同大的按鈕 —— 放大後超出視窗的格子不能是 ImGui 項目，否則會把視窗撐大。
    /// 圖示維持原尺寸、只拉開位置，放大換到的是定位精度。
    /// </remarks>
    private int DrawRadar(in Textures tex, int[] chestCounts, int[] located, int playerCell, MinimapOverlay overlay, Vector2 playerGrid)
    {
        var view = View;
        ImGui.InvisibleButton("###ddradar", view.Size);
        var hovered = ImGui.IsItemHovered();
        var clicked = hovered && ImGui.IsItemClicked();
        var mouse = ImGui.GetMousePos();
        var hoveredRoom = hovered ? MinimapGeometry.RoomAtGridPoint(view.ToGrid(mouse)) : -1;

        var dl = ImGui.GetWindowDrawList();
        var min = view.Origin;
        var max = view.Origin + view.Size;
        var cell = CellPixels * view.Zoom;
        string? hoveredHoardTooltip = null;
        var hoveredEnemies = 0;

        dl.AddRectFilled(min, max, ColorRadarBackground);
        dl.PushClipRect(min, max, true);
        try
        {
            for (var i = 0; i < 25; ++i)
            {
                var cellScreen = view.ToScreen(new Vector2(i % 5 * CellPixels, i / 5 * CellPixels));
                var tile = (byte)State.Rooms[i] & 0xF;
                var highlight = CurrentDestination > 0 && CurrentDestination == i;
                var (uv0, uv1) = TileUv(tile, false, view.Scale);
                dl.AddImage(tex.Rooms.Handle, cellScreen, cellScreen + new Vector2(cell), uv0, uv1, ImGui.GetColorU32(tile > 0 ? new Vector4(1f) : new Vector4(0.6f)));
                if (highlight)
                    dl.AddRect(cellScreen, cellScreen + new Vector2(cell), ImGui.GetColorU32(new Vector4(0, 0.6f, 0, 1)), 0f, ImDrawFlags.None, 2f * view.Scale);
                if (i == playerCell)
                    dl.AddImage(tex.Map.Handle, cellScreen + new Vector2(12f * view.Zoom), cellScreen + new Vector2(76f * view.Zoom), new Vector2(0.2424f, 0.4571f), new Vector2(0.4848f, 0.6857f));
            }

            DrawFogAndTrail(dl, overlay);

            for (var i = 0; i < 25; ++i)
            {
                var cellScreen = view.ToScreen(new Vector2(i % 5 * CellPixels, i / 5 * CellPixels));
                var iconAt = cellScreen + new Vector2(28f, 44f) * view.Zoom;
                if (State.Rooms[i].HasFlag(RoomFlags.Passage))
                    DrawCairnIcon(dl, tex.Passage, tex.PassageActive, iconAt, 32f * view.Zoom);
                if (State.Rooms[i].HasFlag(RoomFlags.Return))
                    DrawCairnIcon(dl, tex.Return, tex.ReturnActive, iconAt, 32f * view.Zoom);

                DrawChests(i, cellScreen, view.Zoom, chestCounts, located, tex);
                var hoardTooltip = DrawHoards(i, cellScreen, view.Zoom);
                var enemies = DrawEnemyCount(i, cellScreen, view.Zoom);
                if (i == hoveredRoom)
                {
                    hoveredHoardTooltip = hoardTooltip;
                    hoveredEnemies = enemies;
                }
            }

            DrawMobs(dl, overlay);
            DrawPlayer(view.ToScreen(playerGrid), Player.Rotation, Config.PlayerMarkerScale * view.Scale);
        }
        finally
        {
            dl.PopClipRect();
        }
        dl.AddRect(min, max, ColorRadarBorder, 0f, ImDrawFlags.None, view.Scale);

        var dest = -1;
        if (hoveredRoom >= 0)
        {
            var isValidDestination = State.Rooms[hoveredRoom] > 0 && hoveredRoom != playerCell;
            var tip = RoomTooltip(hoveredRoom, chestCounts, located, hoveredHoardTooltip, hoveredEnemies, isValidDestination, HoveredMobTooltip(overlay, mouse));
            if (isValidDestination)
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (tip != null)
                ImGui.SetTooltip(tip);
            if (isValidDestination && clicked)
                dest = hoveredRoom == CurrentDestination ? 0 : hoveredRoom;
        }
        return dest;
    }

    /// <summary>
    /// 雷達的世界座標視圖：真實地形，本人、怪、寶箱、埋藏寶藏都畫在世界座標上。
    /// </summary>
    /// <remarks>
    /// 房間層級的標示（還沒找到的寶箱摘要、通道石、敵人數、目的地框）沒有世界座標，
    /// 畫在以房間中心為中心、與整張地圖同大的一格虛擬框裡；點擊與 tooltip 都取離滑鼠最近的房間中心。
    /// </remarks>
    private int DrawRadarWorld(in Textures tex, int[] chestCounts, int[] located, int playerCell, MinimapOverlay overlay)
    {
        var view = View;
        ImGui.InvisibleButton("###ddradar", view.Size);
        var hovered = ImGui.IsItemHovered();
        var clicked = hovered && ImGui.IsItemClicked();
        var mouse = ImGui.GetMousePos();

        // 不存在的房間不參與「離滑鼠最近」，否則空白處會被歸給一間點不了的房
        Span<Vector2> centers = stackalloc Vector2[DeepDungeonState.NumRooms];
        for (var i = 0; i < centers.Length; ++i)
            centers[i] = State.Rooms[i] > 0 ? overlay.RoomCentersWorld[i] : new Vector2(float.NaN);
        var hoveredRoom = hovered ? MinimapGeometry.NearestRoomCenter(view.ToGrid(mouse), centers, overlay.RoomTolerance) : -1;

        var dl = ImGui.GetWindowDrawList();
        var min = view.Origin;
        var max = view.Origin + view.Size;
        var px = view.Scale;
        var box = new Vector2(CellPixels * px);
        string? hoveredHoardTooltip = null;
        var hoveredEnemies = 0;

        dl.AddRectFilled(min, max, ColorRadarBackground);
        dl.PushClipRect(min, max, true);
        try
        {
            DrawTerrain(dl, overlay, view);
            if (Config.MinimapExploredTrail && overlay.Trail is { } trail)
                DrawTrailWorld(dl, trail, view);
            if (Config.MinimapShowMobs && Config.MinimapRadarDetection)
                DrawDetectionRanges(dl, overlay, view);
            DrawTraps(dl, overlay, view);
            var passageSeen = false;
            var returnSeen = false;
            foreach (var s in overlay.Cairns)
            {
                if (s.Flag)
                    returnSeen = true;
                else
                    passageSeen = true;
            }

            // 石塚（房間框與實際位置兩種）全部先畫完再畫寶箱：相鄰房間的框會重疊，同一圈迴圈裡畫會被下一間的石塚蓋住
            for (var i = 0; i < DeepDungeonState.NumRooms; ++i)
            {
                var c = overlay.RoomCentersWorld[i];
                if (!float.IsFinite(c.X) || !float.IsFinite(c.Y))
                    continue;
                var cellScreen = view.ToScreen(c) - box * 0.5f;
                if (CurrentDestination > 0 && CurrentDestination == i)
                    dl.AddRect(cellScreen, cellScreen + box, ImGui.GetColorU32(new Vector4(0, 0.6f, 0, 1)), 0f, ImDrawFlags.None, 2f * px);
                // 物件表裡看過石塚就畫在實際位置（DrawCairns）；沒看過才畫在房間框裡、淡色＝位置不確定
                var iconAt = cellScreen + new Vector2(28f, 44f) * px;
                if (State.Rooms[i].HasFlag(RoomFlags.Passage) && !passageSeen)
                    DrawCairnIcon(dl, tex.Passage, tex.PassageActive, iconAt, 32f * px, ColorRoomLevelFaint);
                if (State.Rooms[i].HasFlag(RoomFlags.Return) && !returnSeen)
                    DrawCairnIcon(dl, tex.Return, tex.ReturnActive, iconAt, 32f * px, ColorRoomLevelFaint);
            }
            DrawCairns(dl, overlay, view, tex);

            for (var i = 0; i < DeepDungeonState.NumRooms; ++i)
            {
                var c = overlay.RoomCentersWorld[i];
                if (!float.IsFinite(c.X) || !float.IsFinite(c.Y))
                    continue;
                var cellScreen = view.ToScreen(c) - box * 0.5f;
                DrawChests(i, cellScreen, px, chestCounts, located, tex);
                var hoardTooltip = DrawHoards(i, cellScreen, px);
                var enemies = DrawEnemyCount(i, cellScreen, px);
                if (i == hoveredRoom)
                {
                    hoveredHoardTooltip = hoardTooltip;
                    hoveredEnemies = enemies;
                }
            }

            DrawMobs(dl, overlay);
            DrawPlayer(view.ToScreen(overlay.PlayerWorld), Player.Rotation, Config.PlayerMarkerScale * px);
        }
        finally
        {
            dl.PopClipRect();
        }
        dl.AddRect(min, max, ColorRadarBorder, 0f, ImDrawFlags.None, px);

        var dest = -1;
        if (hoveredRoom >= 0)
        {
            var isValidDestination = State.Rooms[hoveredRoom] > 0 && hoveredRoom != playerCell;
            var tip = RoomTooltip(hoveredRoom, chestCounts, located, hoveredHoardTooltip, hoveredEnemies, isValidDestination, HoveredMobTooltip(overlay, mouse));
            if (isValidDestination)
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (tip != null)
                ImGui.SetTooltip(tip);
            if (isValidDestination && clicked)
                dest = hoveredRoom == CurrentDestination ? 0 : hoveredRoom;
        }
        return dest;
    }

    /// <summary>障礙圖貼圖：整張一次畫，或只畫看過的格子（每列連續的一段一次）。</summary>
    private static void DrawTerrain(ImDrawListPtr dl, MinimapOverlay overlay, MinimapView view)
    {
        var tex = overlay.TerrainTexture!;
        var tOrigin = overlay.TerrainOrigin;
        var tSize = overlay.TerrainSize;
        var mask = overlay.TerrainReveal;
        if (mask == null)
        {
            dl.AddImage(tex.Handle, view.ToScreen(tOrigin), view.ToScreen(tOrigin + tSize));
            return;
        }

        var (x0, y0, x1, y1) = mask.CellRange(view.ToGrid(view.Origin), view.ToGrid(view.Origin + view.Size));
        var cell = mask.CellYalms;
        for (var y = y0; y < y1; ++y)
        {
            var x = x0;
            while (mask.NextRun(y, ref x, x1, out var start, out var end))
            {
                var w0 = Vector2.Clamp(mask.Origin + new Vector2(start, y) * cell, tOrigin, tOrigin + tSize);
                var w1 = Vector2.Clamp(mask.Origin + new Vector2(end, y + 1) * cell, tOrigin, tOrigin + tSize);
                if (w1.X <= w0.X || w1.Y <= w0.Y)
                    continue;
                dl.AddImage(tex.Handle, view.ToScreen(w0), view.ToScreen(w1), (w0 - tOrigin) / tSize, (w1 - tOrigin) / tSize);
            }
        }
    }

    private static void DrawTrailWorld(ImDrawListPtr dl, TrailRecorder trail, MinimapView view)
    {
        var n = trail.Count;
        if (_trailScreenScratch.Length < n)
            _trailScreenScratch = new Vector2[trail.Capacity];
        var pts = _trailScreenScratch;
        for (var i = 0; i < n; ++i)
            pts[i] = view.ToScreen(new Vector2(trail.X(i), trail.Z(i)));

        var from = 0;
        while (MinimapGeometry.NextTrailRun(pts.AsSpan(0, n), trail.Breaks, ref from, out var start, out var count))
        {
            dl.AddPolyline(ref pts[start], count, ColorShadow, ImDrawFlags.None, 3f * view.Scale);
            dl.AddPolyline(ref pts[start], count, ColorTrail, ImDrawFlags.None, 1.5f * view.Scale);
        }
    }

    /// <summary>格內點位的螢幕座標：世界座標視圖直接用世界座標，其餘用格內偏移。</summary>
    private Vector2 SpotScreen(Vector2 cellScreen, float zoom, Vector2 cellOffset, Vector2 world)
        => View.IsWorld ? View.ToScreen(world) : cellScreen + (new Vector2(CellHalfPixels) + cellOffset) * zoom;

    private Vector2 MobScreen(in MobSpot m)
        => View.IsWorld ? View.ToScreen(m.World) : View.ToScreen(MinimapGeometry.GridPoint(m.Room, m.CellOffset));

    /// <summary>格子左下角的敵人數；回傳數到的隻數（0＝沒畫）。</summary>
    private int DrawEnemyCount(int room, Vector2 cellScreen, float zoom)
    {
        var enemies = RoomEnemies != null && room < RoomEnemies.Count ? RoomEnemies[room] : 0;
        if (enemies <= 0)
            return 0;
        // 左下角：上排是寶箱、中間是玩家箭頭與寶箱點位、(28,44) 是通道石／回歸點，左下是唯一還空著的角落
        var px = View.Scale;
        var at = cellScreen + new Vector2(4f * px, CellPixels * zoom - 20f * px);
        // 通道石還沒開的時候找剩下的怪最有價值；開了之後淡化，避免全程視覺噪音
        var color = State.PassageActive ? ColorEnemyCountDim : ColorEnemyCount;
        var dl = ImGui.GetWindowDrawList();
        dl.AddText(at + new Vector2(px), ColorCountShadow, $"x{enemies}");
        dl.AddText(at, color, $"x{enemies}");
        return enemies;
    }

    /// <summary>某一格 tooltip 的全文；沒有任何東西可說時回 null。</summary>
    private string? RoomTooltip(int room, int[] chestCounts, int[] located, string? hoardTooltip, int enemies, bool isValidDestination, string? mobTooltip)
    {
        // tooltip 藏的是「為什麼／細節」，不是「有沒有問題」——有幾個寶箱、找到沒有，格子上已經看得見了。
        var tip = ChestTooltip(room, chestCounts, located);
        if (hoardTooltip != null)
            tip = tip == null ? hoardTooltip : $"{tip}\n{hoardTooltip}";
        if (enemies > 0)
        {
            var line = string.Format(Loc.T("DD_RoomEnemies", "{0} enemies detected here"), enemies);
            tip = tip == null ? line : $"{line}\n{tip}";
        }
        if (mobTooltip != null)
            tip = tip == null ? mobTooltip : $"{mobTooltip}\n{tip}";
        if (isValidDestination)
        {
            var click = room == CurrentDestination
                ? Loc.T("DD_ClickToClearDestination", "Click to clear destination")
                : Loc.T("DD_ClickToSetDestination", "Click to set destination");
            tip = tip == null ? click : $"{tip}\n{click}";
        }
        return tip;
    }

    /// <summary>
    /// 走過的路（實線）與看過的範圍（淡色）。
    /// </summary>
    /// <remarks>
    /// 範圍是「走過的路往外 <see cref="FogRevealYalms"/> 碼」的近似，不是真正的視線，所以用淡色；路是真的走過，所以用實線。
    /// </remarks>
    private void DrawFogAndTrail(ImDrawListPtr dl, MinimapOverlay overlay)
    {
        var view = View;
        if (Config.MinimapExploredTrail)
        {
            var fog = overlay.Fog;
            for (var sy = 0; sy < FogGrid.SubCount; ++sy)
            {
                var run = -1;
                for (var sx = 0; sx <= FogGrid.SubCount; ++sx)
                {
                    var on = sx < FogGrid.SubCount && fog.IsRevealed(sx, sy);
                    if (on && run < 0)
                    {
                        run = sx;
                    }
                    else if (!on && run >= 0)
                    {
                        dl.AddRectFilled(view.ToScreen(new Vector2(run * FogGrid.SubPixels, sy * FogGrid.SubPixels)),
                            view.ToScreen(new Vector2(sx * FogGrid.SubPixels, (sy + 1) * FogGrid.SubPixels)), ColorFog);
                        run = -1;
                    }
                }
            }

            DrawTrail(dl, overlay, view);
        }
    }

    // 換算到螢幕座標的暫存；只在主執行緒的繪製裡用
    private static Vector2[] _trailScreenScratch = [];

    private static void DrawTrail(ImDrawListPtr dl, MinimapOverlay overlay, MinimapView view)
    {
        var n = Math.Min(overlay.TrailCount, overlay.TrailGrid.Length);
        if (_trailScreenScratch.Length < n)
            _trailScreenScratch = new Vector2[overlay.TrailGrid.Length];
        var pts = _trailScreenScratch;
        var grid = overlay.TrailGrid.AsSpan(0, n);
        for (var i = 0; i < n; ++i)
            pts[i] = view.ToScreen(grid[i]);

        var from = 0;
        while (MinimapGeometry.NextTrailRun(grid, overlay.TrailBreak.AsSpan(0, n), ref from, out var start, out var count))
        {
            dl.AddPolyline(ref pts[start], count, ColorShadow, ImDrawFlags.None, 3f * view.Scale);
            dl.AddPolyline(ref pts[start], count, ColorTrail, ImDrawFlags.None, 1.5f * view.Scale);
        }
    }

    private void DrawMobs(ImDrawListPtr dl, MinimapOverlay overlay)
    {
        if (!Config.MinimapShowMobs)
            return;
        var view = View;
        var px = view.Scale;
        var r = MobRadius * px;
        var mobs = overlay.Mobs;
        var count = mobs.Count;
        for (var i = 0; i < count; ++i)
        {
            var m = mobs[i];
            var c = MobScreen(m);
            var col = MobColor(m.Aggro);
            // 位置超出格子＝只是大概（淡色）；在格子裡＝實際位置（實色）；世界座標視圖一律是實際位置
            if (m.Approximate && !view.IsWorld)
                col = (col & 0x00FFFFFFu) | 0x70000000u;

            if (m.Aggro == MobAggroKind.Sight)
            {
                var tip = c + MinimapGeometry.FacingOnMap(m.FacingRad) * (r + 6f * px);
                dl.AddLine(c, tip, ColorShadow, 3.5f * px);
                dl.AddLine(c, tip, col, 1.6f * px);
            }
            dl.AddCircleFilled(c, r + 1.5f * px, ColorShadow);
            dl.AddCircleFilled(c, r, col);
            if (m.Engagement != MobEngagement.Idle)
            {
                var thick = (m.Engagement == MobEngagement.TargetingYou ? 2.4f : 1.2f) * px;
                dl.AddCircle(c, r + 3f * px, ColorShadow, 0, thick + 1.5f * px);
                dl.AddCircle(c, r + 3f * px, ColorMobRing, 0, thick);
            }
        }
    }

    /// <summary>
    /// 還沒發現你的怪的偵測範圍：視覺＝面向扇形、其餘＝圓，細外框＋很淡的填色；只畫碰得到視圖的。
    /// </summary>
    /// <remarks>
    /// 形狀與半徑和繞怪同一份（<see cref="MobSpot.DetectRadius"/>、<see cref="MobSpot.NearRadius"/> 由 AutoClear 用繞怪的同一個函式算）；扇形半角同 AutoClear 的 SightHalfAngle（45°）。
    /// 近距加寬時外框畫成聯集的一條閉合路徑，填色拆成主扇形加兩側不重疊的窄扇形，重疊處才不會疊色。
    /// </remarks>
    private static void DrawDetectionRanges(ImDrawListPtr dl, MinimapOverlay overlay, MinimapView view)
    {
        const float halfAngle = MathF.PI / 4f;
        var lo = view.ToGrid(view.Origin);
        var hi = view.ToGrid(view.Origin + view.Size);
        var thick = view.Scale;
        foreach (var m in overlay.Mobs)
        {
            var r = m.DetectRadius;
            if (!(r > 0f) || m.World.X + r < lo.X || m.World.X - r > hi.X || m.World.Y + r < lo.Y || m.World.Y - r > hi.Y)
                continue;
            var c = view.ToScreen(m.World);
            var rs = r * view.Zoom;
            var col = MobColor(m.Aggro);
            var fill = col & 0x00FFFFFFu | 0x1E000000u;
            var line = col & 0x00FFFFFFu | 0xB4000000u;
            if (m.Aggro == MobAggroKind.Sight && m.NearRadius > 0f && m.NearHalfAngleRad > halfAngle)
            {
                var (a0, a1) = MinimapGeometry.ConeScreenArc(m.FacingRad, halfAngle);
                var (w0, w1) = MinimapGeometry.ConeScreenArc(m.FacingRad, m.NearHalfAngleRad);
                var ns = m.NearRadius * view.Zoom;
                dl.PathLineTo(c);
                dl.PathArcTo(c, rs, a0, a1, 12);
                dl.PathFillConvex(fill);
                dl.PathLineTo(c);
                dl.PathArcTo(c, ns, w0, a0, 4);
                dl.PathFillConvex(fill);
                dl.PathLineTo(c);
                dl.PathArcTo(c, ns, a1, w1, 4);
                dl.PathFillConvex(fill);
                dl.PathLineTo(c);
                dl.PathArcTo(c, ns, w0, a0, 4);
                dl.PathArcTo(c, rs, a0, a1, 12);
                dl.PathArcTo(c, ns, a1, w1, 4);
                dl.PathStroke(line, ImDrawFlags.Closed, thick);
            }
            else if (m.Aggro == MobAggroKind.Sight)
            {
                var (a0, a1) = MinimapGeometry.ConeScreenArc(m.FacingRad, halfAngle);
                dl.PathLineTo(c);
                dl.PathArcTo(c, rs, a0, a1, 12);
                dl.PathFillConvex(fill);
                dl.PathLineTo(c);
                dl.PathArcTo(c, rs, a0, a1, 12);
                dl.PathStroke(line, ImDrawFlags.Closed, thick);
            }
            else
            {
                dl.AddCircleFilled(c, rs, fill, 24);
                dl.AddCircle(c, rs, line, 24, thick);
            }
        }
    }

    /// <summary>全景照出的陷阱＝實心菱形（PalacePal／NecroLens 同一套分色）；踩過的＝灰色空心。</summary>
    private static void DrawTraps(ImDrawListPtr dl, MinimapOverlay overlay, MinimapView view)
    {
        var px = view.Scale;
        var r = TrapMarkerRadius * px;
        foreach (var t in overlay.SpentTraps)
            Diamond(dl, view.ToScreen(t), r, ColorUnknown, false, px);
        foreach (var t in overlay.Traps)
        {
            var spent = false;
            foreach (var s in overlay.SpentTraps)
                spent |= Vector2.DistanceSquared(s, t.World) <= 4f;
            if (!spent)
                Diamond(dl, view.ToScreen(t.World), r, TrapColor(t.Oid), true, px);
        }
    }

    private static void Diamond(ImDrawListPtr dl, Vector2 c, float r, uint col, bool filled, float px)
    {
        var n = c - new Vector2(0, r);
        var e = c + new Vector2(r, 0);
        var s = c + new Vector2(0, r);
        var w = c - new Vector2(r, 0);
        if (filled)
            dl.AddQuadFilled(n, e, s, w, col);
        dl.AddQuad(n, e, s, w, ColorShadow, 2.5f * px);
        dl.AddQuad(n, e, s, w, filled ? 0xFF000000u : col, (filled ? 1f : 1.5f) * px);
    }

    // ABGR；陷阱 EObj 2007182～2007186、2009504、2013284、2014939（與 AutoClear.RevealedTrapOIDs 同一組），色值同 PalacePal／NecroLens
    private static uint TrapColor(uint oid) => oid switch
    {
        0x1EA08E => 0xFF5A5AFFu, // 地雷
        0x1EA08F => 0xFF4AD2FFu, // 誘餌
        0x1EA090 => 0xFFFF7DC7u, // 弱化
        0x1EA091 => 0xFFF7C34Fu, // 妨礙
        _ => 0xFF7AE06Eu,        // 變身類
    };

    /// <summary>石塚畫在物件表看過的實際位置；啟用與否沿用房間圖示（開／關兩種圖）。</summary>
    private static void DrawCairns(ImDrawListPtr dl, MinimapOverlay overlay, MinimapView view, in Textures tex)
    {
        var size = CairnIconSize * view.Scale;
        var half = new Vector2(size * 0.5f);
        foreach (var s in overlay.Cairns)
        {
            var c = view.ToScreen(s.World);
            DrawCairnIcon(dl, s.Flag ? tex.Return : tex.Passage, s.Flag ? tex.ReturnActive : tex.PassageActive, c - half, size);
        }
    }

    /// <summary>石塚圖示；未啟用的外面加一圈邊線（理由見 <see cref="ColorCairnClosedRing"/>）。邊線透明度跟著 <paramref name="tint"/> 走，淡色＝位置不確定的慣例不變。</summary>
    /// <remarks>呼叫端要在寶箱之前畫：石塚不可蓋住寶箱圖示與「?」。</remarks>
    private static void DrawCairnIcon(ImDrawListPtr dl, Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap icon, bool active, Vector2 min, float size, uint tint = 0xFFFFFFFFu)
    {
        if (!active)
        {
            var center = min + new Vector2(size * 0.5f);
            var r = size * 0.5f;
            var w = MathF.Max(1f, size / 16f);
            var alpha = (tint >> 24) / 255f;
            dl.AddCircle(center, r, ScaleAlpha(ColorCairnClosedHalo, alpha), 0, w * 2.2f);
            dl.AddCircle(center, r, ScaleAlpha(ColorCairnClosedRing, alpha), 0, w);
        }
        dl.AddImage(icon.Handle, min, min + new Vector2(size), default, Vector2.One, tint);
    }

    private static uint ScaleAlpha(uint abgr, float alpha) => ((uint)((abgr >> 24) * Math.Clamp(alpha, 0f, 1f)) << 24) | (abgr & 0x00FFFFFFu);

    private static uint MobColor(MobAggroKind? kind) => kind switch
    {
        MobAggroKind.Sight => ColorMobSight,
        MobAggroKind.Sound => ColorMobSound,
        MobAggroKind.Proximity => ColorMobProximity,
        _ => ColorUnknown,
    };

    /// <summary>滑鼠底下那隻怪的說明；沒有就回 null。只在格子被 hover 時呼叫。</summary>
    private string? HoveredMobTooltip(MinimapOverlay? overlay, Vector2 mouse)
    {
        if (overlay == null || !Config.MinimapShowMobs)
            return null;
        var view = View;
        var best = -1;
        var hit = (MobRadius + 3f) * view.Scale;
        var bestSq = hit * hit;
        var mobs = overlay.Mobs;
        for (var i = 0; i < mobs.Count; ++i)
        {
            var d = MobScreen(mobs[i]) - mouse;
            var dsq = d.LengthSquared();
            if (dsq <= bestSq)
            {
                bestSq = dsq;
                best = i;
            }
        }
        if (best < 0)
            return null;

        var m = mobs[best];
        var aggro = m.Aggro switch
        {
            MobAggroKind.Sight => Loc.T("DD_MobAggroSight", "detects by sight (only in front of it)"),
            MobAggroKind.Sound => Loc.T("DD_MobAggroSound", "detects by sound (reacts when you move)"),
            MobAggroKind.Proximity => Loc.T("DD_MobAggroProximity", "detects by proximity"),
            _ => Loc.T("DD_MobAggroUnknown", "detection type unknown"),
        };
        var state = m.Engagement switch
        {
            MobEngagement.TargetingYou => Loc.T("DD_MobTargetingYou", "in combat, targeting you"),
            MobEngagement.InCombat => Loc.T("DD_MobInCombat", "in combat"),
            _ => Loc.T("DD_MobIdle", "has not noticed you"),
        };
        var line = string.Format(Loc.T("DD_MobTooltip", "{0}: {1}, {2}"), m.Name.Length > 0 ? m.Name : "?", aggro, state);
        return m.Approximate && !view.IsWorld
            ? $"{line}\n{Loc.T("DD_MobApproximate", "Outside its room's square on the map - the position shown is approximate.")}"
            : line;
    }

    /// <summary>
    /// 畫某一格的寶箱標示；要接進該格 tooltip 的說明文字由 <see cref="ChestTooltip"/> 在懸停時另外組。
    /// </summary>
    /// <param name="cellScreen">格子左上角的螢幕座標。</param>
    /// <param name="zoom">格子放大倍率：只拉開格內點位，圖示維持原尺寸。</param>
    private void DrawChests(int room, Vector2 cellScreen, float zoom, int[] chestCounts, int[] located, in Textures tex)
    {
        var dl = ImGui.GetWindowDrawList();
        var px = View.Scale;
        var icon = SpotIconSize * px;

        // ① 已找到實體位置的：直接畫在格子裡的真實點位上
        if (ChestSpots != null)
        {
            var lenS = ChestSpots.Count;
            for (var i = 0; i < lenS; ++i)
            {
                var s = ChestSpots[i];
                if (s.Room != room)
                    continue;

                var screen = SpotScreen(cellScreen, zoom, s.CellOffset, s.World) - new Vector2(icon * 0.5f);
                if (s.Slot == UnknownChestSlot)
                    dl.AddText(screen + new Vector2(icon * 0.25f, 0f), ColorUnknown, "?");
                else
                    dl.AddImage(SlotTexture(s.Slot, tex).Handle, screen, screen + new Vector2(icon));
                // NecroLens 風格：有外框、不疊顏色
                dl.AddRect(screen - new Vector2(px), screen + new Vector2(icon + px), ColorConfirmedOutline, 3f * px);
            }
        }

        // ② 地圖清單說有、但還沒找到實體的：上排摘要，半透明＋問號＋還沒找到的數量
        Span<(int Slot, int Total, int Located, int Remaining)> pending = stackalloc (int, int, int, int)[ChestTypeSlots];
        var count = 0;
        for (var s = 0; s < ChestTypeSlots; ++s)
        {
            var idx = room * ChestTypeSlots + s;
            var total = chestCounts[idx];
            var remaining = total - located[idx];
            if (remaining > 0)
                pending[count++] = (s, total, located[idx], remaining);
        }

        // 一格 88px。三種以內用 28px 一階（圖示 26px），出現未知型別而變成四種時縮到 21px 一階。
        var step = (count > 3 ? 21f : 28f) * px;
        var size = step - 2f * px;

        for (var e = 0; e < count; ++e)
        {
            var (slot, total, locatedCount, remaining) = pending[e];

            var screen = cellScreen + new Vector2(2f * px + e * step, 2f * px);

            if (slot == UnknownChestSlot)
            {
                // 沒有對應圖示的型別：畫框加問號。🔴 不要因為「不認得」就不畫。
                dl.AddRect(screen, screen + new Vector2(size), ColorUnknown, 3f * px);
                dl.AddText(screen + new Vector2(size * 0.28f, size * 0.1f), ColorUnknown, "?");
            }
            else
            {
                dl.AddImage(SlotTexture(slot, tex).Handle, screen, screen + new Vector2(size), default, new Vector2(1f),
                    ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.45f)));
            }

            // 🔴 位置不明的角標問號：這是「不知道」本身，一定要留在格子上，不能只寫進 tooltip
            dl.AddText(screen + new Vector2(size - 8f * px, -4f * px), ColorUnknown, "?");

            if (remaining > 1)
            {
                // 帶一格陰影，免得白字落在金寶箱圖示上看不見
                var at = screen + new Vector2(size - 9f * px, size - 16f * px);
                dl.AddText(at + new Vector2(px), ColorCountShadow, $"{remaining}");
                dl.AddText(at, ColorCount, $"{remaining}");
            }
        }
    }

    /// <summary>某一格寶箱的 tooltip 說明文字（沒有寶箱時回 null）；讀的是 <see cref="DrawChests"/> 同一幀畫的那兩張計數表。</summary>
    private string? ChestTooltip(int room, int[] chestCounts, int[] located)
    {
        List<string>? tips = null;
        for (var s = 0; s < ChestTypeSlots; ++s)
        {
            var n = _openedScratch[room * ChestTypeSlots + s];
            if (n > 0)
                (tips ??= []).Add(string.Format(Loc.T("DD_ChestOpened", "{0} x{1}: opened"), SlotName(s), n));
        }

        // tooltip 走「每種型別一行」而不是「每個實體一行」——同房三個銅寶箱不必刷三行。
        // ⚠️ 也因為這樣，字串仍然是 {0} x{1} 兩個參數：格式字串的參數個數改了而譯文沒跟著改，
        //    `string.Format` 會在執行期擲 FormatException，而且只有進到深牢才會踩到。
        if (ChestSpots != null)
        {
            for (var s = 0; s < ChestTypeSlots; ++s)
            {
                var n = located[room * ChestTypeSlots + s];
                if (n > 0)
                    (tips ??= []).Add(string.Format(Loc.T("DD_ChestLocated", "{0} x{1}: located"), SlotName(s), n));
            }
        }

        for (var s = 0; s < ChestTypeSlots; ++s)
        {
            var idx = room * ChestTypeSlots + s;
            var total = chestCounts[idx];
            if (total - located[idx] <= 0)
                continue;
            (tips ??= []).Add(ChestSpots == null
                ? string.Format(Loc.T("DD_ChestPositionUnavailable", "{0} x{1}: the map lists it, but the exact spot cannot be shown on this floor"), SlotName(s), total)
                : string.Format(Loc.T("DD_ChestNotSeenYet", "{0} x{1}: the map lists it, {2} located so far"), SlotName(s), total, located[idx]));
        }

        return tips == null ? null : string.Join("\n", tips);
    }

    /// <summary>與 <c>ImRaii.PushId(字串)</c> 同一個 ID（同樣的 UTF-8 位元組），但不配置；<c>using</c> 結束時彈出。</summary>
    private readonly struct IdScope : IDisposable
    {
        public IdScope(ImU8String id) => ImGui.PushID(id);
        public void Dispose() => ImGui.PopID();
    }

    /// <summary>
    /// 畫某一格裡的埋藏寶藏，回傳要接進該格 tooltip 的說明文字（這一格沒有就回 null）。
    /// </summary>
    /// <remarks>
    /// 「已現形」畫實心、「還埋著」畫空心，兩者都來自遊戲自己放的事件物件。
    /// <para>
    /// 🔴 遊戲的深牢地圖資料本身<b>不含</b>埋藏寶藏的位置，所以「這一格到底有沒有」在沒有實體時
    /// 的正確表現就是<b>什麼都不畫</b>——不畫問號去暗示某一格有，也不拿別人玩過的紀錄去猜
    /// （為什麼不猜，見 <see cref="HoardKind"/> 上的裁決紀錄）。
    /// 唯一需要說出口的「不知道」是「偵測到了但放不上小地圖」，那一行由 <see cref="AutoClear"/> 印。
    /// </para>
    /// </remarks>
    private string? DrawHoards(int room, Vector2 cellScreen, float zoom)
    {
        if (HoardSpots == null)
            return null;

        var dl = ImGui.GetWindowDrawList();
        var best = (HoardKind?)null;
        var count = HoardSpots.Count;

        for (var i = 0; i < count; ++i)
        {
            var s = HoardSpots[i];
            if (s.Room != room)
                continue;

            // 與 DrawChests 同一套換算
            var center = SpotScreen(cellScreen, zoom, s.CellOffset, s.World);

            var r = HoardMarkerRadius * View.Scale;

            // 菱形四角
            var top = new Vector2(center.X, center.Y - r);
            var right = new Vector2(center.X + r, center.Y);
            var bottom = new Vector2(center.X, center.Y + r);
            var left = new Vector2(center.X - r, center.Y);

            // NecroLens 風格：先深色外框再本體，不疊半透明色塊。
            dl.AddQuad(top, right, bottom, left, ColorCountShadow, 3f * View.Scale);
            if (s.Kind == HoardKind.Revealed)
                dl.AddQuadFilled(top, right, bottom, left, ColorHoard);
            else
                dl.AddQuad(top, right, bottom, left, ColorHoard, 1.6f * View.Scale);

            // 🔴 一格裡混著兩態時，tooltip 要講最有把握的那一個，不是第一個碰到的
            if (best == null || s.Kind > best)
                best = s.Kind;
        }

        return best switch
        {
            HoardKind.Revealed => Loc.T("DD_HoardRevealed", "Accursed Hoard: uncovered here, ready to be taken"),
            HoardKind.Buried => Loc.T("DD_HoardBuried", "Accursed Hoard: buried here (invisible in game until you dig it up)"),
            _ => null,
        };
    }

    private static Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap SlotTexture(int slot, in Textures tex)
        => slot == 0 ? tex.Bronze : slot == 1 ? tex.Silver : tex.Gold;

    private static string SlotName(int slot) => slot switch
    {
        0 => Loc.T("DD_ChestBronze", "bronze coffer"),
        1 => Loc.T("DD_ChestSilver", "silver coffer"),
        2 => Loc.T("DD_ChestGold", "gold coffer"),
        _ => Loc.T("DD_ChestUnknownType", "coffer of an unrecognized type"),
    };

    /// <summary>
    /// 把最後一次 <see cref="Draw"/> 的寶箱繪製決策組成一行診斷文字。
    /// </summary>
    /// <remarks>
    /// 🔴 這一行的用途是把「資料 → 繪製決策」的斷點釘死：
    /// log 說某一格要畫、使用者卻看不到 ⇒ 斷在<b>渲染側</b>（圖示沒載到、位置算歪、被別的東西蓋住…）；
    /// log 根本沒提到那一格 ⇒ 斷在<b>資料側</b>（房號歸屬、型別過濾…）。
    /// 兩邊都要列出來：<c>地圖 n 已定位 0</c> 是「上排摘要要畫」，<c>地圖 0 已定位 n</c> 是
    /// 「遊戲的寶箱清單沒列、但 <c>ObjectTable</c> 看得到實體」——後者今天完全沒有任何顯示能透露。
    /// <para>📌 診斷字串刻意<b>不</b>進在地化：它是寫給 log 的，不是介面文字。</para>
    /// </remarks>
    public string FormatChestDiagnostic()
    {
        var sb = new StringBuilder(192);
        sb.Append("[DD] 小地圖寶箱摘要 樓層 ").Append(State.Floor)
          .Append(" 版面 ").Append(State.Progress.Tileset)
          .Append(ChestSpots == null ? " 座標校驗未過（整層只畫摘要）：" : " 座標校驗通過：");

        var counts = _diagChestCounts;
        var located = _diagLocated;
        if (counts == null || located == null)
        {
            sb.Append("（還沒畫過任何一幀）");
            return sb.ToString();
        }

        // 遊戲當幀的清單另外數一次：累積值是單調的，看不出遊戲有沒有在縮清單，
        // 而「遊戲的清單縮了」正是這裡要量的東西。
        // 📌 刻意**不**把當幀值算進節流簽章——它每幾秒就變一次，算進去等於取消節流。
        var live = new int[DeepDungeonState.NumRooms * ChestTypeSlots];
        CountChests(State, live);

        var any = false;
        var liveTotal = 0;
        for (var room = 0; room < DeepDungeonState.NumRooms; ++room)
        {
            for (var s = 0; s < ChestTypeSlots; ++s)
            {
                var idx = room * ChestTypeSlots + s;
                var total = counts[idx];
                var loc = located[idx];
                liveTotal += live[idx];
                if (total == 0 && loc == 0 && live[idx] == 0)
                    continue;
                if (any)
                    sb.Append('、');
                any = true;
                var pending = total - loc;
                sb.Append("cell").Append(room).Append('=').Append(SlotDiagName(s))
                  .Append(" 本層累積").Append(total)
                  .Append(" 當幀").Append(live[idx])
                  .Append(" 已定位").Append(loc)
                  .Append(" 已開").Append(_openedScratch[idx])
                  .Append(" 摘要待畫").Append(pending > 0 ? pending : 0);
            }
        }
        if (!any)
            sb.Append("（遊戲的寶箱清單沒列任何東西，ObjectTable 也沒看到）");
        else if (liveTotal == 0)
            sb.Append("　※ 遊戲當幀的寶箱清單是空的，畫出來的全部來自本層累積值");
        return sb.ToString();
    }

    /// <summary>
    /// 寶箱繪製決策的內容簽章（FNV-1a 64）。
    /// </summary>
    /// <remarks>
    /// 只涵蓋「哪一格哪一型別各幾個、其中幾個已定位」與樓層／版面／座標閘門狀態。
    /// 格內像素位置刻意不算進來，理由見 <see cref="ChestDiagSignature"/>。
    /// </remarks>
    private ulong ComputeChestDiagSignature(int[] chestCounts, int[] located)
    {
        var h = 14695981039346656037ul;
        h = MixHash(h, State.Floor);
        h = MixHash(h, State.Progress.Tileset);
        h = MixHash(h, ChestSpots == null ? 1u : 0u);
        var len = chestCounts.Length;
        for (var i = 0; i < len; ++i)
        {
            var total = chestCounts[i];
            var loc = located[i];
            if (total == 0 && loc == 0)
                continue;
            h = MixHash(MixHash(MixHash(h, (uint)i), (uint)total), (uint)loc);
        }
        return h;
    }

    private static ulong MixHash(ulong h, uint v) => (h ^ v) * 1099511628211ul;

    /// <summary>診斷用的型別名。刻意不走 <c>Loc.T</c>——這是 log 文字，不是介面文字。</summary>
    internal static string SlotDiagName(int slot) => slot switch
    {
        0 => "銅",
        1 => "銀",
        2 => "金",
        _ => "未知型別",
    };

    /// <summary>
    /// 畫玩家所在位置的方向箭頭。
    /// </summary>
    /// <param name="scale">
    /// 箭頭縮放倍率（設定倍率×字級倍率）。所有尺寸都以樞紐（<paramref name="center"/>，格子中心或本人的格內位置）為準縮放，
    /// 箭頭往樞紐收縮、不往左上角收縮；外形與舊貼圖同大，樞紐同樣在圓身中心。
    /// </param>
    /// <remarks>
    /// 📌 只縮箭頭。玩家所在房間底下那張 64px 底圖（`mapTex` 那次 <c>ImGui.Image</c>）是
    /// 「你在這一間」的房間標示，語意不同，不跟著縮。
    /// </remarks>
    private static void DrawPlayer(Vector2 center, Angle rotation, float scale)
    {
        var fwd = Rotate(new(0f, -1f), -rotation.Cos(), rotation.Sin());
        var angle = MathF.Atan2(fwd.Y, fwd.X);
        var dl = ImGui.GetWindowDrawList();
        var r = PlayerBodyRadius * scale;
        var tip = PlayerTipDistance * scale;
        var rim = MathF.Max(1f, 1.5f * scale);
        PathTeardrop(dl, center, angle, r + rim, tip + rim * tip / MathF.Sqrt(tip * tip - r * r));
        dl.PathFillConvex(ColorPlayerRim);
        PathTeardrop(dl, center, angle, r, tip);
        dl.PathFillConvex(ColorPlayerFill);
        PathTeardrop(dl, center, angle, r, tip);
        dl.PathStroke(ColorPlayerOutline, ImDrawFlags.Closed, MathF.Max(1f, 1.5f * scale));
        dl.AddCircleFilled(center, PlayerDotRadius * scale, ColorPlayerDot);
    }

    // 水滴外形照遊戲箭頭貼圖量的：圓身半徑 20、尖端離樞紐 32.5、中心點半徑 5（原尺寸像素），樞紐＝圓心＝本人位置
    private const float PlayerBodyRadius = 20f, PlayerTipDistance = 32.5f, PlayerDotRadius = 5f;

    /// <summary>圓身＋朝 <paramref name="angle"/> 的尖端，兩條切線接起來的凸多邊形路徑（呼叫端負責 Fill／Stroke）。</summary>
    private static void PathTeardrop(ImDrawListPtr dl, Vector2 center, float angle, float radius, float tip)
    {
        var half = MathF.Acos(radius / tip);
        dl.PathArcTo(center, radius, angle + half, angle + 2f * MathF.PI - half, 24);
        dl.PathLineTo(center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * tip);
    }

    private static Vector2 Rotate(Vector2 v, float cosA, float sinA) => new(v.X * cosA - v.Y * sinA, v.X * sinA + v.Y * cosA);
}
