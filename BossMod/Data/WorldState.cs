using System.Runtime.CompilerServices;

namespace BossMod;

// this class represents parts of a world state that are interesting to boss modules
// it does not know anything about dalamud, so it can be used for UI test - there is a separate utility that updates it based on game state every frame
// world state is supposed to be modified using "operations" - this provides opportunity to listen and react to state changes
public sealed class WorldState
{
    // state access
    public ulong QPF;
    public string GameVersion;
    public FrameState Frame;
    public ushort CurrentZone;
    public ushort CurrentCFCID;
    public readonly Dictionary<string, string> RSVEntries = [];
    public readonly WaymarkState Waymarks = new();
    public readonly ActorState Actors = new();
    public readonly PartyState Party;
    public readonly ClientState Client = new();
    public readonly DeepDungeonState DeepDungeon = new();
    public readonly NetworkState Network = new();

    public DateTime CurrentTime => Frame.Timestamp;

    // 實機那一份（Plugin 建、卸載時清）；重播／模擬器各有自己的 WorldState。模組碰原生 UI 或外部 IPC 前用它判「是不是實機」
    public static WorldState? Live { get; internal set; }
    public bool IsLive => ReferenceEquals(this, Live);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public DateTime FutureTime(double deltaSeconds) => Frame.Timestamp.AddSeconds(deltaSeconds);

    public WorldState(ulong qpf, string gameVersion)
    {
        QPF = qpf;
        GameVersion = gameVersion;
        Party = new(Actors);
    }

    // state modification
    public Event<Operation> Modified = new();
    public abstract record class Operation
    {
        public DateTime Timestamp; // TODO: reconsider this field; it's very convenient for replays, but not really needed for operations themselves, and is filled late

        internal void Execute(WorldState ws)
        {
            Exec(ws);
            Timestamp = ws.CurrentTime;
        }

        protected abstract void Exec(WorldState ws);
        public abstract void Write(ReplayRecorder.Output output);
    }

    public void Execute(Operation op)
    {
        op.Execute(this);
        Modified.Fire(op);
    }

    // generate a set of operations that would turn default-constructed state into current state
    public List<Operation> CompareToInitial()
    {
        var waymarks = Waymarks.CompareToInitial();
        var actors = Actors.CompareToInitial();
        var party = Party.CompareToInitial();
        var client = Client.CompareToInitial();
        // var network = Network.CompareToInitial();
        var deepdungeon = DeepDungeon.CompareToInitial();
        List<Operation> ops = new(RSVEntries.Count + waymarks.Count + actors.Count + party.Count + client.Count + deepdungeon.Count + 2); // todo add network back

        if (CurrentTime != default)
            ops.Add(new OpFrameStart(Frame, default, Client.GaugePayload, Client.CameraAzimuth));
        if (CurrentZone != default || CurrentCFCID != default)
            ops.Add(new OpZoneChange(CurrentZone, CurrentCFCID));
        foreach (var (k, v) in RSVEntries)
            ops.Add(new OpRSVData(k, v));
        ops.AddRange(waymarks);
        ops.AddRange(actors);
        ops.AddRange(party);
        ops.AddRange(client);
        // ops.AddRange(network);
        ops.AddRange(deepdungeon);
        return ops;
    }
    // implementation of operations
    public Event<OpFrameStart> FrameStarted = new();
    public sealed record class OpFrameStart(in FrameState Frame, TimeSpan PrevUpdateTime, ClientState.Gauge GaugePayload, Angle CameraAzimuth) : Operation
    {
        public FrameState Frame { get; private set; } = Frame;
        public TimeSpan PrevUpdateTime { get; private set; } = PrevUpdateTime;
        public ClientState.Gauge GaugePayload { get; private set; } = GaugePayload;
        public Angle CameraAzimuth { get; private set; } = CameraAzimuth;

        // 契約：只給即時同步路徑每幀重填同一個實例用，省掉每幀一個物件。
        // 前提是收到這個物件的訂閱者（FrameStarted、Modified）都當場用完、不留著；要留著的訂閱者必須自己複製內容。
        // 重播路徑每一筆仍然各自新建（Replay.Ops 會留著它們），不可以走這裡。
        internal void Refill(in FrameState frame, TimeSpan prevUpdateTime, ClientState.Gauge gaugePayload, Angle cameraAzimuth)
        {
            Timestamp = default; // 與新建的實例一致：Exec 期間還沒有時間戳
            Frame = frame;
            PrevUpdateTime = prevUpdateTime;
            GaugePayload = gaugePayload;
            CameraAzimuth = cameraAzimuth;
        }

        protected override void Exec(WorldState ws)
        {
            ws.Frame = Frame;
            ws.Client.CameraAzimuth = CameraAzimuth;
            ws.Client.GaugePayload = GaugePayload;
            ws.Client.Tick(Frame.Duration);
            ws.Actors.Tick(Frame);
            ws.FrameStarted.Fire(this);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("FRAM"u8)
            .Emit(PrevUpdateTime.TotalMilliseconds, "f3")
            .Emit()
            .Emit(GaugePayload.Low, "X16")
            .Emit(GaugePayload.High, "X16")
            .Emit(Frame.QPC)
            .Emit(Frame.Index)
            .Emit(Frame.DurationRaw)
            .Emit(Frame.Duration)
            .Emit(Frame.TickSpeedMultiplier)
            .Emit(CameraAzimuth);
    }

    public Event<OpUserMarker> UserMarkerAdded = new();
    public sealed record class OpUserMarker(string Text) : Operation
    {
        protected override void Exec(WorldState ws) => ws.UserMarkerAdded.Fire(this);
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("UMRK"u8).Emit(Text);
    }

    public Event<OpRSVData> RSVDataReceived = new();
    public sealed record class OpRSVData(string Key, string Value) : Operation
    {
        protected override void Exec(WorldState ws)
        {
            Service.LuminaRSV[Key] = Encoding.UTF8.GetBytes(Value); // TODO: reconsider...
            ws.RSVEntries[Key] = Value;
            ws.RSVDataReceived.Fire(this);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("RSV "u8).Emit(Key).Emit(Value);
    }

    public Event<OpZoneChange> CurrentZoneChanged = new();
    public sealed record class OpZoneChange(ushort Zone, ushort CFCID) : Operation
    {
        protected override void Exec(WorldState ws)
        {
            ws.CurrentZone = Zone;
            ws.CurrentCFCID = CFCID;
            ws.CurrentZoneChanged.Fire(this);
        }
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("ZONE"u8).Emit(Zone).Emit(CFCID);
    }

    // global events
    public Event<OpDirectorUpdate> DirectorUpdate = new();
    public sealed record class OpDirectorUpdate(uint DirectorID, uint UpdateID, uint Param1, uint Param2, uint Param3, uint Param4) : Operation
    {
        protected override void Exec(WorldState ws) => ws.DirectorUpdate.Fire(this);
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("DIRU"u8).Emit(DirectorID, "X8").Emit(UpdateID, "X8").Emit(Param1, "X8").Emit(Param2, "X8").Emit(Param3, "X8").Emit(Param4, "X8");
    }

    public Event<OpEnvControl> EnvControl = new();
    public sealed record class OpEnvControl(byte Index, uint State) : Operation
    {
        protected override void Exec(WorldState ws) => ws.EnvControl.Fire(this);
        public override void Write(ReplayRecorder.Output output) => output.EmitFourCC("ENVC"u8).Emit(Index, "X2").Emit(State, "X8");
    }

    public Event<OpSystemLogMessage> SystemLogMessage = new();
    public sealed record class OpSystemLogMessage(uint MessageId, int[] Args) : Operation
    {
        public readonly int[] Args = Args;

        protected override void Exec(WorldState ws) => ws.SystemLogMessage.Fire(this);
        public override void Write(ReplayRecorder.Output output)
        {
            output.EmitFourCC("SLOG"u8).Emit(MessageId);
            output.Emit(Args.Length);
            foreach (var arg in Args)
                output.Emit(arg);
        }
    }
}
