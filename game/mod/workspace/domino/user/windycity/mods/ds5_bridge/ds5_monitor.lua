--[[
    DS5 Watch Dogs 原版 Domino 监听图 v1.2 (ds5_monitor)
    ─────────────────────────────────────────────
    挂载游戏原版监听器：
      · LoadingScreenMonitor_v2               — 加载界面状态（加载/主菜单不顶扳机）
      · PawnHealthMonitor_v3                  — 受击、血量、死亡事件
      · AdrenalineMonitor                     — 专注模式（Focus / 子弹时间）
      · Mods/Scripts_Loader/WeaponWheelMonitor — 毫秒级轮盘切枪槽位
      · FelonyTargetMonitor（安全可选）        — ctOS 扫描（0%→100%）、正式追捕、逃脱冷却
]]

export = {}

local function Bridge()
    _G._DS5_BRIDGE = _G._DS5_BRIDGE or {
        health = 100,
        dead = false,
        focus = false,
        loading = true,
        scanning = false,
        scanStartTime = 0,
        evading = false,
        chased = false,
        heatLevel = 0,
        wheelSlot = "",
        wheelOpen = false,
        damagedSeq = 0,
        events = {},
        dirty = false,
        monitorReady = false,
    }
    return _G._DS5_BRIDGE
end

local function PushBridgeEvent(name)
    local b = Bridge()
    table.insert(b.events, name)
    if #b.events > 24 then table.remove(b.events, 1) end
    b.dirty = true
end

function export:LuaDependencies()
    return {}
end

function export:Create(cbox)
    cbox:RegisterBox("Domino/System/LoadingScreenMonitor_v2.lua")
    cbox:RegisterBox("Domino/System/PawnHealthMonitor_v3.lua")
    cbox:RegisterBox("Domino/System/AdrenalineMonitor.lua")
    cbox:RegisterBox("Domino/System/Mods/Scripts_Loader/WeaponWheelMonitor.lua")
    pcall(function() cbox:RegisterBox("Domino/System/FelonyTargetMonitor.lua") end)
end

function export:Init(cbox)
    local l0

    -- [0] 加载画面监听
    self[0] = cbox:CreateBox("Domino/System/LoadingScreenMonitor_v2.lua")
    l0 = self[0]
    l0._graph = self
    l0.Out = DummyFunction
    l0.Enabled = DummyFunction
    l0.Disabled = DummyFunction
    l0.LoadingScreenEnded = self.f_0_LoadingScreenEnded
    l0.LoadingScreenStarted = self.f_0_LoadingScreenStarted

    -- [1] 玩家血量与受击/死亡监听
    self[1] = cbox:CreateBox("Domino/System/PawnHealthMonitor_v3.lua")
    l0 = self[1]
    l0._graph = self
    l0.Enabled = DummyFunction
    l0.Disabled = DummyFunction
    l0.Damaged = self.f_1_Damaged
    l0.Killed = self.f_1_Killed
    l0.AllDead = DummyFunction
    l0.IsUnderwater = DummyFunction
    l0.DeadChecked = DummyFunction
    l0.HealthChecked = self.f_1_HealthChecked

    -- [2] 专注模式监听
    self[2] = cbox:CreateBox("Domino/System/AdrenalineMonitor.lua")
    l0 = self[2]
    l0._graph = self
    l0.Enabled = DummyFunction
    l0.Disabled = DummyFunction
    l0.OnAdrenalineStart = self.f_2_FocusStart
    l0.OnAdrenalineEnd = self.f_2_FocusEnd
    l0.OnAdrenalineRefilled = DummyFunction
    l0.OnAdrenalineEmpty = self.f_2_FocusEnd

    -- [3] 武器轮盘实时监听
    self[3] = cbox:CreateBox("Domino/System/Mods/Scripts_Loader/WeaponWheelMonitor.lua")
    l0 = self[3]
    l0._graph = self
    l0.Enabled = DummyFunction
    l0.Disabled = DummyFunction
    l0.OnWeaponWheelOpened = self.f_3_WheelOpened
    l0.OnWeaponWheelClosed = self.f_3_WheelClosed
    l0.OnWeaponWheelIndexSelected = self.f_3_IndexSelected
    l0.GotItemCountAtWheelPos = DummyFunction
    l0.ItemInWheelTrue = DummyFunction
    l0.ItemInWheelFalse = DummyFunction

    -- [4] 通缉与 ctOS 扫描监听（安全创建，兼容不同版本原版盒子回调名）
    pcall(function()
        local fm = cbox:CreateBox("Domino/System/FelonyTargetMonitor.lua")
        if fm then
            self[4] = fm
            fm._graph = self
            fm.Out = DummyFunction
            fm.Started = DummyFunction
            fm.Stopped = DummyFunction
            fm.None = self.f_4_None
            fm.DenunciatorStarted = self.f_4_ScanStart
            fm.DenunciatorInterrupted = self.f_4_ScanStop
            fm.DenunciatorFinished = self.f_4_ChaseStart
            fm.ScanStarted = self.f_4_ScanStart
            fm.ScanSuccess = self.f_4_ChaseStart
            fm.ScanFailure = self.f_4_ScanStop
            fm.Chasing = self.f_4_ChaseStart
            fm.Searching = self.f_4_Evading
            fm.Evaded = self.f_4_None
            fm.TargetKilled = self.f_4_None
            fm.LevelChanged = self.f_4_LevelChanged
            fm.TargetDetected = self.f_4_ChaseStart
            fm.TargetLost = self.f_4_Evading
        end
    end)
end

function export:ShutDown()
    for _, v in pairs(self) do
        if type(v) == "table" and v.ShutDown ~= self.ShutDown and v ~= self._graph and v.ShutDown ~= nil then
            pcall(function() v:ShutDown() end)
        end
    end
end

function export:In()
    local l0 = self[0]
    pcall(function() l0:Enable() end)
    -- 注意：此处不提前把 loading 设为 false，避免载入进度条期间提前触发扳机！
    -- 仅在 LoadingScreenEnded 真正完成后才解除 loading 并绑定监听器。
end

function export:BindMonitors()
    local ok, pawn = pcall(GetLocalPlayerEntityId)
    if not ok or not pawn then return end

    local b = Bridge()
    b.dead = false
    b.health = 100
    b.focus = false
    b.loading = false
    b.scanning = false
    b.evading = false
    b.chased = false
    b.monitorReady = true
    b.dirty = true

    local h = self[1]
    if h then
        pcall(function()
            h:Disable()
            h.Pawn = pawn
            h:Enable()
        end)
    end

    local a = self[2]
    if a then pcall(function() a:Enable() end) end

    local w = self[3]
    if w then
        pcall(function()
            w:Disable()
            w.pawn = pawn
            w:Enable()
        end)
    end

    local fm = self[4]
    if fm then
        pcall(function()
            fm.Target = pawn
            fm.FelonyType = "Police"
            fm:Start()
        end)
    end
end

function export:f_0_LoadingScreenStarted()
    self = self._graph
    local b = Bridge()
    b.loading = true
    b.focus = false
    b.scanning = false
    b.dirty = true
end

function export:f_0_LoadingScreenEnded()
    self = self._graph
    self:BindMonitors()
end

function export:f_1_Damaged()
    self = self._graph
    local b = Bridge()
    local h = self[1]
    if h then
        local val = h.Health or h.HealthValue or h.CurrentHealth or h.HealthPercentage
        if type(val) == "number" then
            if val <= 1.01 and val >= 0 then val = val * 100 end
            b.health = val
        else
            b.health = math.max(10, (b.health or 100) - 18)
        end
        pcall(function() h:CheckHealth() end)
    end
    b.damagedSeq = (b.damagedSeq or 0) + 1
    PushBridgeEvent("damaged")
end

function export:f_1_HealthChecked()
    self = self._graph
    local b = Bridge()
    local h = self[1]
    if h then
        local val = h.Health or h.HealthValue or h.CurrentHealth or h.HealthPercentage
        if type(val) == "number" then
            if val <= 1.01 and val >= 0 then val = val * 100 end
            b.health = val
            b.dirty = true
        end
    end
end

function export:f_1_Killed()
    self = self._graph
    local b = Bridge()
    b.dead = true
    b.health = 0
    b.focus = false
    b.scanning = false
    b.chased = false
    b.evading = false
    b.heatLevel = 0
    PushBridgeEvent("dead")
end

function export:f_2_FocusStart()
    self = self._graph
    local b = Bridge()
    b.focus = true
    PushBridgeEvent("focus_enter")
end

function export:f_2_FocusEnd()
    self = self._graph
    local b = Bridge()
    b.focus = false
    PushBridgeEvent("focus_exit")
end

function export:f_3_WheelOpened()
    self = self._graph
    local b = Bridge()
    b.wheelOpen = true
    PushBridgeEvent("wheel_open")
end

function export:f_3_WheelClosed()
    self = self._graph
    local b = Bridge()
    b.wheelOpen = false
    PushBridgeEvent("wheel_close")
end

function export:f_3_IndexSelected()
    self = self._graph
    local b = Bridge()
    local w = self[3]
    if w and type(w.SelectedWeaponIndex) == "string" and w.SelectedWeaponIndex ~= "" then
        b.wheelSlot = w.SelectedWeaponIndex
    end
    PushBridgeEvent("weapon_swap")
end

function export:f_4_ScanStart()
    self = self._graph
    local b = Bridge()
    b.scanning = true
    b.evading = false
    b.scanStartTime = os.clock()
    PushBridgeEvent("ctos_scan_start")
end

function export:f_4_ScanStop()
    self = self._graph
    local b = Bridge()
    b.scanning = false
    b.dirty = true
end

function export:f_4_ChaseStart()
    self = self._graph
    local b = Bridge()
    b.scanning = false
    b.evading = false
    b.chased = true
    if (b.heatLevel or 0) < 1 then b.heatLevel = 1 end
    PushBridgeEvent("wanted_gained")
end

function export:f_4_Evading()
    self = self._graph
    local b = Bridge()
    b.scanning = false
    b.chased = false
    b.evading = true
    b.dirty = true
end

function export:f_4_None()
    self = self._graph
    local b = Bridge()
    local wasWanted = b.chased or b.evading or (b.heatLevel or 0) > 0
    b.scanning = false
    b.chased = false
    b.evading = false
    b.heatLevel = 0
    if wasWanted then PushBridgeEvent("wanted_lost") else b.dirty = true end
end

function export:f_4_LevelChanged()
    self = self._graph
    local b = Bridge()
    local fm = self[4]
    if fm and type(fm.Level) == "number" then
        b.heatLevel = math.max(1, math.min(5, math.floor(fm.Level + 0.5)))
    end
    b.dirty = true
end

_compilerVersion = 4
