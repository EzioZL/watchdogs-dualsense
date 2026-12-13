using System;
using System.IO;
using DS5WD;

static void Check(bool ok, string test)
{
    if (!ok) throw new Exception(test);
    Console.WriteLine("PASS " + test);
}

string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;
try
{
    var state = Path.Combine(dir, "ds5_state.txt");
    var ammo = Path.Combine(dir, "ds5_ammo.txt");
    var bridge = new GameStateBridge(state);
    var stamp = DateTime.UtcNow.AddMinutes(-1);
    GameState Read(string data)
    {
        stamp = stamp.AddSeconds(1);
        File.WriteAllText(ammo, data);
        File.SetLastWriteTimeUtc(ammo, stamp);
        File.WriteAllText(state, "monitor=0.000000\nwheelpos=\n");
        File.SetLastWriteTimeUtc(state, stamp);
        return bridge.Poll();
    }
    var id = new AmmoWeaponIdentifier();
    var a = Read("pistol:104.000000,ar:360.000000,smg:0,shotgun:1.0,sniper:0,gl:0,battery:0,frag:0");
    Check(a.IsStale() && !a.MonitorReady && a.WheelPos == "", "old state is stale");
    Check(AmmoWeaponIdentifier.ChannelCount(a.AmmoTable) == 6 && a.AmmoTable["pistol"] == 104, "six channels");
    id.Update(a.AmmoTable, 10, false);
    id.Update(Read("pistol:104,ar:359.000000").AmmoTable, 20, true);
    Check(id.LockedWeapon == "AssaultRifles.AK47" && id.Confidence == 5, "decimal replay without monitor");
    id.Update(Read("pistol:0,ar:0").AmmoTable, 30, true);
    Check(id.LockedAtMs == 20, "ignore inventory reset");
    var malformed = Read("pistol:-1,ar:3.75,gl:hello,battery:2");
    Check(malformed.AmmoTable.Count == 1, "reject invalid counters");
    id.Predict("Pistols.1911", 40);
    id.UpdateWheelPos("Bottom", 45);
    Check(id.Confidence == 3 && id.LockedWeapon == "SniperRifles.SVD", "monitor overrides prediction");
    id.Update(Read("ar:3").AmmoTable, 50, false);
    id.Update(Read("ar:2").AmmoTable, 60, false);
    Check(id.LockedAtMs == 45, "ignore unrelated drop");
    id.Update(Read("ar:1").AmmoTable, 70, true);
    Check(id.Confidence == 5 && id.LockedWeapon == "AssaultRifles.AK47", "correct with fresh counter");
    string Gesture(byte x, byte y, bool allowed, bool cancel)
    {
        var w = new WheelPrediction();
        var p = new DualSenseInput { Buttons1 = 1, RightStickX = x, RightStickY = y };
        w.Sample(p, allowed, 0);
        w.Sample(p, allowed, 100);
        p.Buttons0 = (byte)(cancel ? 0x40 : 0);
        w.Sample(p, allowed, 210);
        p.Buttons1 = 0;
        return w.Sample(p, true, 250);
    }
    Check(Gesture(255, 128, true, false) == "AssaultRifles.AK47", "right sector = assault rifle");
    Check(Gesture(0, 128, true, false) == "Shotguns.M1014", "left sector = shotgun");
    Check(Gesture(128, 255, true, false) == "SniperRifles.SVD", "bottom sector = sniper");
    Check(Gesture(128, 0, true, false) == "Pistols.1911", "top sector = pistol");
    Check(Gesture(255, 128, false, false) == null && Gesture(255, 128, true, true) == null &&
          Gesture(130, 128, true, false) == null && Gesture(240, 16, true, false) == null, "blocked, cancelled, dead zone, diagonal item slot");
}
finally { Directory.Delete(dir, true); }
