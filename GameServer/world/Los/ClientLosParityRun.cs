using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DOL.AI.Brain;

namespace DOL.GS;

/// <summary>Explicit local diagnostic. Never consulted by gameplay visibility.</summary>
public sealed class ClientLosParityRun
{
    private static ClientLosParityRun _active;
    private readonly GamePlayer _player;
    private readonly ClientLosProbe.Session _session;
    private readonly List<GameNPC> _proxies = new();
    private readonly string[] _rows;
    private readonly StreamWriter _output;
    private readonly ECSGameTimer _timer;
    private readonly int _settleMs;
    private int _index = 1, _phase, _matches, _mismatches, _unknown;
    private GameNPC _source, _target;
    private string _current;
    private bool _finished;
    private long _teleportTick, _waitStarted;
    private int _expectedZone, _requestX, _requestY, _requestZ;
    public string Status { get; private set; } = "starting";
    public static string CurrentStatus => _active?.Status ?? "No parity run started.";

    public static string Start(GamePlayer player, string samples, string results, int settleMs = 3000)
    {
        if (_active != null && !_active._finished)
            throw new InvalidOperationException("A parity run is already active.");
        if (player.Client.Account.PrivLevel < 3)
            throw new InvalidOperationException("Parity diagnostics require an admin test character.");
        _active = new ClientLosParityRun(player, samples, results, settleMs);
        return _active.Status;
    }

    public static void Stop() => _active?.Finish("Stopped by operator");

    private ClientLosParityRun(GamePlayer player, string samples, string results, int settleMs)
    {
        if (settleMs < 1000 || settleMs > 30000)
            throw new ArgumentOutOfRangeException(nameof(settleMs));
        _rows = File.ReadAllLines(samples);
        if (_rows.Length < 2 || _rows[0] != "zone,region,index,source_x,source_y,source_z,target_x,target_y,target_z")
            throw new InvalidDataException("Unexpected sample CSV header.");
        _output = new StreamWriter(new FileStream(results, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        _output.AutoFlush = true;
        _output.WriteLine(_rows[0] + ",source_id,target_id,server_los,client_los,status,elapsed_ms,observer_x,observer_y,observer_z,settle_ms,utc");
        _player = player;
        _settleMs = settleMs;
        _session = ClientLosProbe.Begin(player);
        _player.StartInvulnerabilityTimer(3600000, null);
        _timer = new ECSGameTimer(player, Tick, 100);
    }

    private int Tick(ECSGameTimer timer)
    {
        try
        {
            if (_finished) return 0;
            if (_player.Client.ClientState != GameClient.eClientState.Playing)
            {
                if (_waitStarted == 0) _waitStarted = Environment.TickCount64;
                if (Environment.TickCount64 - _waitStarted > 60000)
                {
                    Finish("Client unavailable for 60 seconds");
                    return 0;
                }
                return 250;
            }
            _waitStarted = 0;
            if (_phase == 0)
            {
                if (_index >= _rows.Length) { Finish("Complete"); return 0; }
                _current = _rows[_index];
                string[] columns = _current.Split(',');
                if (columns.Length != 9) throw new InvalidDataException("Invalid sample row");
                int[] v = new int[9];
                for (int i = 0; i < 9; i++) v[i] = int.Parse(columns[i], CultureInfo.InvariantCulture);
                ushort region = checked((ushort)v[1]);
                if (v[3] < 0 || v[4] < 0 || v[6] < 0 || v[7] < 0 || v[5] < 0 || v[5] > 65525 || v[8] < 0 || v[8] > 65535)
                    throw new InvalidDataException("Sample coordinates cannot be represented by client packets");
                _expectedZone = v[0];
                _teleportTick = GameLoop.GameLoopTime;
                if (!_player.MoveTo(region, v[3], v[4], v[5] + 10, 0))
                    throw new InvalidOperationException("Observer teleport failed at " + _current);
                _source = Spawn(region, v[3], v[4], v[5], "LoS source " + _index);
                _target = Spawn(region, v[6], v[7], v[8], "LoS target " + _index);
                if (_source.CurrentZone?.ID != _expectedZone || _target.CurrentZone?.ID != _expectedZone)
                    throw new InvalidDataException("Sample endpoint is outside its declared zone");
                _phase = 1;
                UpdateStatus();
                return _settleMs;
            }
            if (_phase == 1)
            {
                if (!ObserverReady())
                {
                    if (GameLoop.GameLoopTime - _teleportTick > 30000)
                    {
                        RecordUnavailable("ObserverNotReady");
                        return 100;
                    }
                    return 250;
                }
                // Explicit creates after region load, followed by another settling interval.
                _player.Out.SendNPCCreate(_source);
                _player.Out.SendNPCCreate(_target);
                _phase = 2;
                return 1000;
            }
            if (_phase == 2)
            {
                if (!ObserverReady())
                {
                    RecordUnavailable("ObserverMovedOrUnloaded");
                    return 100;
                }
                _requestX = _player.X; _requestY = _player.Y; _requestZ = _player.Z;
                _session.Request(_source, _target, 5000);
                _phase = 3;
                return 100;
            }
            ClientLosProbe.Result result = _session.Poll();
            if (result == null) return 100;
            if (result.Matches == true) _matches++;
            else if (result.Matches == false) _mismatches++;
            else _unknown++;
            _output.WriteLine(_current + $",{result.SourceObjectId},{result.TargetObjectId},{result.ServerHasLineOfSight},{result.ClientHasLineOfSight},{result.Status},{result.ElapsedMilliseconds},{_requestX},{_requestY},{_requestZ},{_settleMs},{DateTime.UtcNow:O}");
            _index++;
            _phase = 0;
            UpdateStatus();
            return 100;
        }
        catch (Exception ex)
        {
            Finish("ERROR: " + ex.Message);
            return 0;
        }
    }

    private bool ObserverReady() => _player.ObjectState == GameObject.eObjectState.Active &&
        ReferenceEquals(_player.CurrentRegion, _source.CurrentRegion) && _player.CurrentZone?.ID == _expectedZone &&
        _player.LastPositionUpdatePacketReceivedTime > _teleportTick + 500 &&
        Math.Abs(_player.X - _source.X) <= 64 && Math.Abs(_player.Y - _source.Y) <= 64 && Math.Abs(_player.Z - _source.Z) <= 96;

    private void RecordUnavailable(string reason)
    {
        _unknown++;
        _output.WriteLine(_current + $",{_source.ObjectID},{_target.ObjectID},,,{reason},0,{_player.X},{_player.Y},{_player.Z},{_settleMs},{DateTime.UtcNow:O}");
        _index++;
        _phase = 0;
        UpdateStatus();
    }

    private GameNPC Spawn(ushort region, int x, int y, int z, string name)
    {
        GameNPC npc = new() { Name = name, Model = 920, Size = 50, Level = 50,
            CurrentRegionID = region, X = x, Y = y, Z = z,
            Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.FLYING };
        npc.SetOwnBrain(new BlankBrain());
        if (!npc.AddToWorld()) throw new InvalidOperationException("Proxy AddToWorld failed");
        _proxies.Add(npc);
        return npc;
    }

    private void UpdateStatus() => Status = $"{_index - 1}/{_rows.Length - 1} sampled; matches={_matches}, mismatches={_mismatches}, inconclusive={_unknown}; current={_current}";

    private void Finish(string reason)
    {
        if (_finished) return;
        _finished = true;
        _timer?.Stop();
        _session.Dispose();
        foreach (GameNPC npc in _proxies) npc.Delete();
        _output.Dispose();
        UpdateStatus();
        Status = reason + ": " + Status;
    }
}
