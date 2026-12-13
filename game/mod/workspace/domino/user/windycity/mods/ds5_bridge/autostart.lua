--[[
    DS5 Watch Dogs 状态导出插件 v1.2（纯净原版全功能版）
    ─────────────────────────────────────────────
    关键突破（基于实测验证）：
      1. GetItemCount 真实参数格式为 "Items.数字哈希"（来自 hacking_wheel.lua 与 Items.lua）：
           电池       "Items.2257375191"
           手枪子弹   "Items.1484820171"
           冲锋枪子弹 "Items.1008085758"
           步枪子弹   "Items.661033441"
           霰弹       "Items.3376957109"
           狙击子弹   "Items.114103786"
           榴弹       "Items.1321691069"
           破片手雷   "Items.3651876853"
      2. 融合 FelonyGetType(pawn) ~= 8 与 FelonyTargetMonitor（ctOS 扫描进度/追捕/逃脱冷却）。
]]

local script = Script("ds5_bridge")

local STATE_FILE = "../data_win64/logs/ds5_state.txt"
local AMMO_FILE  = "../data_win64/logs/ds5_ammo.txt"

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

-- 实测验证的 "Items.数字哈希" 格式
local AMMO_ITEMS = {
    { "Items.1484820171", "pistol"  }, -- PistolBullet.Full
    { "Items.1008085758", "smg"     }, -- SMGBullet.Full
    { "Items.661033441",  "ar"      }, -- ARBullet.Full
    { "Items.3376957109", "shotgun" }, -- Buckshot
    { "Items.114103786",  "sniper"  }, -- SniperBullet
    { "Items.1321691069", "gl"      }, -- GrenadeBullet
    { "Items.3651876853", "frag"    }, -- FragGrenade
    { "Items.2257375191", "battery" }, -- Battery
}

local frame = 0
local extraCursor = 7
local ammoCache = {}
local ammoDirty = false
local eventQueue = {}
local lastFlushedPosZ = 0.0

local cur = {
    pawn = nil,
    inVehicle = 0,
    vehId = nil,
    vhealth = 100.0,
    speed = 0.0,
    vname = "",
    seat = 0,
    posX = 0.0,
    posY = 0.0,
    posZ = 0.0,
    hacking = 0,
    aiming = 0,
    felony = 0,
    felonyRaw = 8,
    reputation = 0,
    battery = 5,
    hackTarget = "",
}

local prev = {
    inVehicle = 0,
    vhealth = 100.0,
    hacking = 0,
    felony = 0,
    seat = 0,
    battery = -1,
    frag = -1,
}

local function Safe(fn, ...)
    if type(fn) ~= "function" then return nil end
    local ok, v = pcall(fn, ...)
    if ok then return v end
    return nil
end

local function PushEvent(name)
    table.insert(eventQueue, name)
    if #eventQueue > 24 then table.remove(eventQueue, 1) end
end

local function FileWrite(path, text)
    local ok, fh = pcall(io.open, path, "w")
    if not ok or not fh then return false end
    local written, result = pcall(function() return fh:write(text) end)
    local closed = pcall(function() fh:close() end)
    return written and result ~= nil and closed
end

local function StepAmmoAndBattery(pawn)
    if not pawn then return end
    -- Sample all six feedback channels, alternating the two unrelated counters.
    for i = 1, 7 do
        local item = AMMO_ITEMS[i == 7 and extraCursor or i]
        local cnt = Safe(GetItemCount, pawn, item[1])
        if type(cnt) == "number" then
            local icnt = math.floor(cnt + 0.5)
            local key = item[2]
            if ammoCache[key] ~= icnt then
                if key == "battery" then
                    if prev.battery > 0 and icnt < prev.battery then
                        PushEvent("hack_used")
                    end
                    prev.battery = icnt
                    cur.battery = icnt
                elseif key == "frag" then
                    if prev.frag >= 0 and icnt < prev.frag then
                        PushEvent("grenade_throw")
                    end
                    prev.frag = icnt
                end
                ammoCache[key] = icnt
                ammoDirty = true
            end
        end
    end
    extraCursor = 15 - extraCursor
end

local function FlushAmmoFile()
    if not ammoDirty then return end
    local parts = {}
    for _, item in ipairs(AMMO_ITEMS) do
        local key = item[2]
        local c = ammoCache[key]
        if c ~= nil then
            table.insert(parts, key .. ":" .. tostring(c))
        end
    end
    ammoDirty = not FileWrite(AMMO_FILE, table.concat(parts, ","))
end

local function SampleMotion(pawn)
    local vehId = Safe(GetCurrentVehicleEntityId, pawn)
    if vehId and Safe(IsEntityInVehicle, pawn, vehId) == 1 then
        cur.inVehicle = 1
        cur.vehId = vehId
        local vh = Safe(GetVehicleHealthPercentage, vehId)
        if type(vh) == "number" then cur.vhealth = vh end
        local sp = Safe(GetVehicleSpeed, pawn)
        if type(sp) == "number" then cur.speed = sp end
        local st = Safe(GetCurrentSeat, pawn)
        if type(st) == "number" then cur.seat = math.floor(st + 0.5) end
        if prev.inVehicle == 0 or cur.vname == "" then
            cur.vname = Safe(GetEntityName, vehId) or ""
        end
        local px = Safe(GetEntityPosition, vehId, 0)
        local py = Safe(GetEntityPosition, vehId, 1)
        local pz = Safe(GetEntityPosition, vehId, 2)
        if type(px) == "number" then cur.posX = px end
        if type(py) == "number" then cur.posY = py end
        if type(pz) == "number" then cur.posZ = pz end
    else
        cur.inVehicle = 0
        cur.vehId = nil
        cur.vhealth = 100.0
        cur.speed = 0.0
        cur.vname = ""
        cur.seat = 0
        local px = Safe(GetEntityPosition, pawn, 0)
        local py = Safe(GetEntityPosition, pawn, 1)
        local pz = Safe(GetEntityPosition, pawn, 2)
        if type(px) == "number" then cur.posX = px end
        if type(py) == "number" then cur.posY = py end
        if type(pz) == "number" then cur.posZ = pz end
    end
end

local function SampleAction(pawn)
    cur.hacking = (Safe(IsHackingModeOn) == 1) and 1 or 0
    cur.aiming  = (Safe(IsPlayerAiming, pawn) == 1) and 1 or 0

    local ent = Safe(GetReticleHitEntity)
    local invalid = Safe(GetInvalidEntityId)
    if ent and (not invalid or ent ~= invalid) then
        cur.hackTarget = Safe(GetEntityName, ent) or ""
    else
        cur.hackTarget = ""
    end

    -- 融合原生 FelonyGetType(pawn) ~= 8 与 FelonyTargetMonitor
    local b = _G._DS5_BRIDGE
    local rawFelony = Safe(FelonyGetType, pawn)
    local apiWanted = 0
    if type(rawFelony) == "number" then
        local rf = math.floor(rawFelony + 0.5)
        cur.felonyRaw = rf
        if rf >= 0 and rf < 8 then
            apiWanted = (b and (b.heatLevel or 0) > 0) and b.heatLevel or 1
        end
    end

    local monWanted = (b and (b.chased or b.evading)) and math.max(1, b.heatLevel or 1) or 0
    cur.felony = math.max(apiWanted, monWanted)

    local rep = Safe(GetCurrentReputationState)
    if type(rep) == "number" then cur.reputation = math.floor(rep + 0.5) end
end

local function FlushState()
    local b = _G._DS5_BRIDGE

    if b and b.events and #b.events > 0 then
        for i = 1, #b.events do PushEvent(b.events[i]) end
        b.events = {}
    end

    if prev.inVehicle == 0 and cur.inVehicle == 1 then PushEvent("enter_vehicle") end
    if prev.inVehicle == 1 and cur.inVehicle == 0 then PushEvent("exit_vehicle") end
    if prev.inVehicle == 1 and cur.inVehicle == 1 and cur.vhealth < prev.vhealth - 1.5 then
        PushEvent("vehicle_hit")
    end
    if prev.inVehicle == 1 and cur.inVehicle == 1 and cur.seat ~= prev.seat then
        PushEvent("seat_change")
    end
    if prev.hacking == 0 and cur.hacking == 1 then PushEvent("hack_enter") end
    if prev.hacking == 1 and cur.hacking == 0 then PushEvent("hack_exit") end
    if cur.felony > prev.felony then PushEvent("wanted_gained") end
    if cur.felony < prev.felony and prev.felony > 0 then PushEvent("wanted_lost") end

    prev.inVehicle = cur.inVehicle
    prev.vhealth = cur.vhealth
    prev.hacking = cur.hacking
    prev.felony = cur.felony
    prev.seat = cur.seat

    local health = (b and type(b.health) == "number") and b.health or 100.0
    local dead = (b and b.dead) and 1 or 0
    if dead == 1 then health = 0.0 end
    local focus = (b and b.focus) and 1 or 0
    -- 仅当 ds5_monitor 实际就绪（整合包 Scripts_Loader 环境）时才信任初始 loading=true，
    -- 防止纯原版 + NexusTools 环境下因无 Scripts_Loader 导致 loading 永久卡死在 1
    local loading = (b and b.monitorReady and b.loading) and 1 or 0
    local scanning = (b and b.scanning) and 1 or 0
    local evading = (b and b.evading) and 1 or 0
    local scanPct = 0.0
    if scanning == 1 and b and b.scanStartTime and b.scanStartTime > 0 then
        -- ctOS 扫描从 0% 到 100% 约 10 秒，提供平滑百分比供灯带和底部 5 颗白灯做实时进度条
        scanPct = math.min(1.0, math.max(0.0, (os.clock() - b.scanStartTime) / 10.5))
    end
    local wheelSlot = (b and type(b.wheelSlot) == "string") and b.wheelSlot or ""
    local wheelOpen = (b and b.wheelOpen) and 1 or 0
    local dmgSeq = (b and b.damagedSeq) or 0
    local mon = (b and b.monitorReady) and 1 or 0

    local lines = {
        "stage=update",
        "tick="        .. tostring(frame),
        "loading="     .. tostring(loading),
        "vehicle="     .. tostring(cur.inVehicle),
        "vhealth="     .. string.format("%.1f", cur.vhealth),
        "vname="       .. tostring(cur.vname),
        "speed="       .. string.format("%.3f", cur.speed),
        "seat="        .. tostring(cur.seat),
        "pos="         .. string.format("%.3f,%.3f,%.3f", cur.posX, cur.posY, cur.posZ),
        "hacking="     .. tostring(cur.hacking),
        "aiming="      .. tostring(cur.aiming),
        "focus="       .. tostring(focus),
        "scanning="    .. tostring(scanning),
        "scanpct="     .. string.format("%.3f", scanPct),
        "evading="     .. tostring(evading),
        "wheelpos="    .. wheelSlot,
        "wheelopen="   .. tostring(wheelOpen),
        "felony="      .. tostring(cur.felony),
        "felonyraw="   .. tostring(cur.felonyRaw),
        "health="      .. string.format("%.1f", health),
        "dead="        .. tostring(dead),
        "battery="     .. tostring(cur.battery),
        "dmgseq="      .. tostring(dmgSeq),
        "monitor="     .. tostring(mon),
        "reputation="  .. tostring(cur.reputation),
        "hacktarget="  .. tostring(cur.hackTarget),
    }

    if #eventQueue > 0 then
        table.insert(lines, "events=" .. table.concat(eventQueue, ","))
        eventQueue = {}
    end

    FileWrite(STATE_FILE, table.concat(lines, "\n"))
    lastFlushedPosZ = cur.posZ
    if b then b.dirty = false end
end

function script:OnLoad()
    Scripts_Loader = Scripts_Loader or {}
    Scripts_Loader.Scripts = Scripts_Loader.Scripts or {}
    local already = false
    for i = 1, #Scripts_Loader.Scripts do
        if Scripts_Loader.Scripts[i] == "ds5_bridge/ds5_monitor" then
            already = true
            break
        end
    end
    if not already then
        table.insert(Scripts_Loader.Scripts, "ds5_bridge/ds5_monitor")
    end
end

function script:OnUpdate()
    pcall(function()
        frame = frame + 1
        local pawn = Safe(GetLocalPlayerEntityId)
        if not pawn then return end
        cur.pawn = pawn

        -- 每次 OnUpdate（~150ms）都实时采样并刷盘，速度翻倍且绝不触发超时防抖！
        SampleMotion(pawn)
        if frame % 2 == 0 then
            SampleAction(pawn)
        end
        StepAmmoAndBattery(pawn)
        FlushAmmoFile()

        FlushState()
    end)
end

function script:OnPlayerEntityChange()
    prev.inVehicle = 0
    prev.vhealth = 100.0
    cur.vname = ""
    local b = _G._DS5_BRIDGE
    if b then
        b.dead = false
        b.health = 100
        b.focus = false
        b.scanning = false
        b.chased = false
        b.evading = false
        b.heatLevel = 0
        b.dirty = true
    end
end
