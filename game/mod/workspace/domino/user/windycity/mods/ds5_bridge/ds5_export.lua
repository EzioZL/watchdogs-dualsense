--[[
    DS5 Watch Dogs 状态导出插件  v0.6
    ─────────────────────────────────────────────
    真正可用的接口（从本机 mod 的 327 个函数里筛出来的）：

      血量    PawnHealthMonitor_v3 盒子（Damaged / Killed / HealthChecked 回调）
      通缉    FelonyGetType(pawn)  -- 读取当前通缉状态
              FelonySetHeat(pawn, n) 范围 0-101
      弹药    ModifyBulletsInClip(pawn, index, n, max) -- 精确读弹匣
              GetItemCount(pawn, itemId) -- 武器持有/备弹
      武器    WeaponWheelMonitor 回调 + 弹药差分

    所有调用都有 pcall 保护，缺失时安静退化。
]]

DS5Export = {}

local STATE_FILE  = "../data_win64/logs/ds5_state.txt"
local AMMO_FILE   = "../data_win64/logs/ds5_ammo.txt"
local WEAPON_FILE = "../data_win64/logs/ds5_weapons.txt"

local SAMPLE_INTERVAL = 0.1
local AMMO_INTERVAL   = 0.15

local prev = {}
local eventQueue = {}
local ammoTimer = 0
local weaponsWritten = false

-- 血量监控盒子
local healthBox = nil
local healthEnabled = false
local lastHealth = 100
local isKilled = false

local function PushEvent(name)
    table.insert(eventQueue, name)
    if #eventQueue > 16 then table.remove(eventQueue, 1) end
end

local function Safe(fn, ...)
    if type(fn) ~= "function" then return nil end
    local ok, v = pcall(fn, ...)
    if ok then return v end
    return nil
end

local function FileWrite(path, text)
    local fh = io.open(path, "w")
    if not fh then return false end
    fh:write(text)
    fh:close()
    return true
end

-- ══════════════════════════════════════════
-- 武器 ID 表（来自游戏 Items.lua 的 Weapon 分类）
-- ══════════════════════════════════════════
local WEAPON_IDS = {
    -- 手枪
    { "2269372494", "Pistols.P9mm" },
    { "879325178",  "Pistols.PX4" },
    { "3058031154", "Pistols.1911" },
    { "1317933865", "Pistols.1911.SpecOps" },
    { "4108766496", "Pistols.M8M" },
    { "3084233885", "Pistols.R33" },
    { "700442068",  "Pistols.357REX" },
    { "1152216775", "Pistols.D50" },
    -- 冲锋枪
    { "1479791293", "SMGs.M1SMG" },
    { "2377767548", "SMGs.SMG11" },
    { "92417902",   "SMGs.Vector45ACP" },
    { "3059215197", "SMGs.R2000" },
    -- 步枪
    { "1236846365", "AssaultRifles.AK47" },
    { "633170941",  "AssaultRifles.416" },
    { "3220571773", "AssaultRifles.417" },
    { "3001183890", "AssaultRifles.ACR" },
    { "2418918813", "AssaultRifles.Goblin" },
    { "2207476061", "AssaultRifles.OCP11" },
    { "900578036",  "AssaultRifles.U100" },
    -- 霰弹枪
    { "3514256627", "Shotguns.M1014" },
    { "770883049",  "Shotguns.SG590" },
    { "2721974924", "Shotguns.D12" },
    { "4180379767", "Shotguns.RSG12" },
    { "1758597562", "Shotguns.ACS12" },
    -- 狙击枪
    { "56535470",   "SniperRifles.SVD" },
    { "1853148229", "SniperRifles.SR25" },
    { "1577674927", "SniperRifles.ACE" },
    { "3745523831", "SniperRifles.M107" },
    -- 榴弹
    { "2234429577", "GrenadeLauncher.G106" },
    { "3139436763", "GrenadeLauncher.GL94" },
}

local function WriteWeaponList()
    if weaponsWritten then return end
    local lines = {}
    for _, w in ipairs(WEAPON_IDS) do
        table.insert(lines, w[1] .. "=" .. w[2])
    end
    if FileWrite(WEAPON_FILE, table.concat(lines, "\n")) then weaponsWritten = true end
end

-- ══════════════════════════════════════════
-- 弹药表：GetItemCount 读每把武器的备弹
-- ══════════════════════════════════════════
local function ExportAmmoTable(pawn)
    local parts = {}
    for _, w in ipairs(WEAPON_IDS) do
        local cnt = Safe(GetItemCount, pawn, w[1])
        if cnt and cnt > 0 then
            table.insert(parts, w[1] .. ":" .. tostring(cnt))
        end
    end
    FileWrite(AMMO_FILE, table.concat(parts, ","))

    -- 同时尝试精确读弹匣（如果接口可用）
    -- ModifyBulletsInClip 的第二个参数是槽位索引 0-3
    local clips = {}
    for i = 0, 3 do
        local ok, v = pcall(ModifyBulletsInClip, pawn, i)
        if ok and type(v) == "number" then
            table.insert(clips, i .. ":" .. tostring(v))
        end
    end
    if #clips > 0 then
        FileWrite("../data_win64/logs/ds5_clips.txt", table.concat(clips, ","))
    end
end

-- ══════════════════════════════════════════
-- 血量监控盒子
-- ══════════════════════════════════════════
local function SetupHealthMonitor(cbox)
    if healthBox then return end
    if not cbox then return end

    local ok, box = pcall(function()
        return cbox:CreateBox("Domino/System/PawnHealthMonitor_v3.lua")
    end)
    if not ok or not box then return end

    healthBox = box
    box._graph = {
        f_Damaged = function()
            PushEvent("damaged")
            -- 受伤后重新查询血量
            local pawn = Safe(GetLocalPlayerEntityId)
            if pawn and box.Health then
                lastHealth = box.Health
            end
        end,
        f_Killed = function()
            isKilled = true
            lastHealth = 0
            PushEvent("killed")
        end,
        f_HealthChecked = function()
            if healthBox and healthBox.Health then
                lastHealth = healthBox.Health
            end
        end,
        f_AllDead = function() isKilled = true end,
        f_IsUnderwater = function() end,
    }

    box.Damaged = function(self) self._graph.f_Damaged() end
    box.Killed = function(self) self._graph.f_Killed() end
    box.HealthChecked = function(self) self._graph.f_HealthChecked() end
    box.AllDead = function(self) self._graph.f_AllDead() end
    box.IsUnderwater = function(self) self._graph.f_IsUnderwater() end

    local pawn = Safe(GetLocalPlayerEntityId)
    if pawn then
        box.Pawn = pawn
        local okE = pcall(function() box:Enable() end)
        healthEnabled = okE
    end
end

-- ══════════════════════════════════════════
-- 通缉等级
-- ══════════════════════════════════════════
local function ReadFelony(pawn)
    -- FelonyGetType 返回当前通缉类型/等级
    local t = Safe(FelonyGetType, pawn)
    if t ~= nil then return t end
    return 0
end

-- ══════════════════════════════════════
-- 黑客目标：准星指着的可黑设施名
-- 用于按设施类型给不同触觉
-- ══════════════════════════════════════
local function ReadHackTarget(pawn)
    -- 不在黑客模式就不报目标
    if Safe(IsHackingModeOn) ~= 1 then return "" end

    local ent = Safe(GetReticleHitEntity)
    if not ent then return "" end

    -- 无效实体就忽略
    local invalid = Safe(GetInvalidEntityId)
    if invalid and ent == invalid then return "" end

    local name = Safe(GetEntityName, ent)
    if not name or name == "" then return "" end
    return name
end

-- ══════════════════════════════════════════
-- 主状态导出
-- ══════════════════════════════════════════
local WHEEL_POS = { "Top", "TopRight", "Right", "BottomRight",
                    "Bottom", "BottomLeft", "Left", "TopLeft" }

local function OccupiedWheelPos(pawn)
    for _, pos in ipairs(WHEEL_POS) do
        local n = Safe(GetItemCountAtWheelPos, pawn, pos)
        if n and n > 0 then return pos, n end
    end
    return nil, 0
end

local function WriteState()
    local pawn = Safe(GetLocalPlayerEntityId)
    if not pawn then return end

    -- 载具
    local vehId = Safe(GetCurrentVehicleEntityId, pawn)
    local inVehicle, vhealth, speed, vname, seat = 0, 100, 0, "", 0

    if vehId and Safe(IsEntityInVehicle, pawn, vehId) == 1 then
        inVehicle = 1
        local vh = Safe(GetVehicleHealthPercentage, vehId); if vh then vhealth = vh end
        local sp = Safe(GetVehicleSpeed, pawn); if sp then speed = sp end
        vname = Safe(GetEntityName, vehId) or ""
        local st = Safe(GetCurrentSeat, pawn); if st then seat = st end
    end

    local hacking = (Safe(IsHackingModeOn) == 1) and 1 or 0
    local aiming  = (Safe(IsPlayerAiming, pawn) == 1) and 1 or 0
    local wheelPos, wheelCount = OccupiedWheelPos(pawn)

    -- 通缉等级（真实读取）
    local felony = ReadFelony(pawn)

    -- 黑客目标
    local hackTarget = ReadHackTarget(pawn)

    -- 血量
    local health = lastHealth
    if isKilled then health = 0 end

    -- 声誉（0-4，和通缉是两回事）
    local rep = Safe(GetCurrentReputationState) or 0

    -- 边沿事件
    if prev.inVehicle == 0 and inVehicle == 1 then PushEvent("enter_vehicle") end
    if prev.inVehicle == 1 and inVehicle == 0 then PushEvent("exit_vehicle") end
    if prev.vhealth and inVehicle == 1 and vhealth < prev.vhealth - 3 then
        PushEvent("vehicle_hit")
    end
    if prev.hacking == 0 and hacking == 1 then PushEvent("hack_enter") end
    if prev.hacking == 1 and hacking == 0 then PushEvent("hack_exit") end
    if prev.wheelPos and wheelPos and prev.wheelPos ~= wheelPos then
        PushEvent("weapon_swap")
    end
    if prev.felony and felony > prev.felony then PushEvent("wanted_gained") end
    if prev.felony and felony < prev.felony and prev.felony > 0 then
        PushEvent("wanted_lost")
    end

    prev.inVehicle, prev.vhealth, prev.hacking = inVehicle, vhealth, hacking
    prev.wheelPos, prev.seat, prev.felony = wheelPos, seat, felony

    -- 写状态
    local lines = {
        "vehicle="   .. tostring(inVehicle),
        "vhealth="   .. string.format("%.1f", vhealth),
        "vname="     .. tostring(vname),
        "speed="     .. string.format("%.3f", speed),
        "seat="      .. tostring(seat),
        "hacking="   .. tostring(hacking),
        "aiming="    .. tostring(aiming),
        "wheelpos="  .. tostring(wheelPos or ""),
        "wheelcount=".. tostring(wheelCount or 0),
        "felony="    .. tostring(felony),
        "health="    .. string.format("%.1f", health),
        "dead="      .. (isKilled and "1" or "0"),
        "reputation=".. tostring(rep),
        "hacktarget=".. tostring(hackTarget),
    }
    if #eventQueue > 0 then
        table.insert(lines, "events=" .. table.concat(eventQueue, ","))
        eventQueue = {}
    end
    FileWrite(STATE_FILE, table.concat(lines, "\n"))

    WriteWeaponList()
end

local script = Script(DS5Export)
local elapsed = 0
local initDone = false

function script:OnLoad()
    -- 血量监控需要在有 cbox 的环境里初始化
    WriteState()
    local pawn = Safe(GetLocalPlayerEntityId)
    if pawn then ExportAmmoTable(pawn) end
end

function script:OnUpdate(dt)
    elapsed = elapsed + dt
    ammoTimer = ammoTimer + dt

    if elapsed >= SAMPLE_INTERVAL then
        elapsed = 0
        WriteState()
    end

    if ammoTimer >= AMMO_INTERVAL then
        ammoTimer = 0
        local pawn = Safe(GetLocalPlayerEntityId)
        if pawn then ExportAmmoTable(pawn) end
    end
end

function DS5ReportEvent(name) PushEvent(name) end
