--[[
    DS5 血量 + 通缉 探针 v2
    ─────────────────────────────────────────────
    验证两件事：
      1. PawnHealthMonitor_v3 盒子能否给出真实血量
      2. FelonyGetType 返回值的实际含义

    这个脚本用 Domino 盒子的标准写法（cbox 环境），
    和游戏自带脚本结构一致。

    输出：data_win64/logs/ds5_health_probe.txt
]]

DS5HealthProbe = {}

local OUT = "../data_win64/logs/ds5_health_probe.txt"

local function W(s)
    local f = io.open(OUT, "a")
    if f then f:write(tostring(s), "\n") f:close() end
end

local function Safe(fn, ...)
    if type(fn) ~= "function" then return nil end
    local ok, v = pcall(fn, ...)
    if ok then return v end
    return nil
end

function DS5HealthProbe:LuaDependencies() return {} end

function DS5HealthProbe:Create(cbox)
    cbox:RegisterBox("Domino/System/PawnHealthMonitor_v3.lua")
end

function DS5HealthProbe:Init(cbox)
    W("========================================")
    W("Health Probe v2  init at " .. tostring(os.time()))
    W("========================================")

    local pawn = Safe(GetLocalPlayerEntityId)
    W("pawn = " .. tostring(pawn))

    -- ── 1. 血量监控盒子 ──
    self.health = cbox:CreateBox("Domino/System/PawnHealthMonitor_v3.lua")
    local h = self.health

    -- 记录盒子里所有可用字段，看有哪些属性
    W("")
    W("=== PawnHealthMonitor_v3 字段 ===")
    for k, v in pairs(h) do
        W(string.format("  %-24s %s", tostring(k), type(v)))
    end

    h._graph = self
    h.Damaged       = self.f_Damaged
    h.Killed        = self.f_Killed
    h.HealthChecked = self.f_HealthChecked
    h.AllDead       = self.f_AllDead
    h.IsUnderwater  = self.f_IsUnderwater
    h.Enabled       = function() W("  [box] Enabled") end
    h.Disabled      = function() W("  [box] Disabled") end

    if pawn then
        h.Pawn = pawn
        local ok = pcall(function() h:Enable() end)
        W("health box Enable() -> " .. tostring(ok))

        -- 试着主动触发一次检查
        local ok2 = pcall(function() h:CheckHealth() end)
        W("CheckHealth() -> " .. tostring(ok2))
    end

    self._graph = self
end

function DS5HealthProbe:f_Damaged()
    W(">>> Damaged 事件触发")
    -- 尝试读各种可能存放血量的字段
    if self.health then
        for _, k in ipairs({ "Health", "HealthValue", "CurrentHealth",
                             "HealthPercentage", "health", "Value" }) do
            local v = self.health[k]
            if v ~= nil then W("    health." .. k .. " = " .. tostring(v)) end
        end
    end
end

function DS5HealthProbe:f_Killed()
    W(">>> Killed 事件触发")
end

function DS5HealthProbe:f_HealthChecked()
    W(">>> HealthChecked 事件触发")
    if self.health then
        for _, k in ipairs({ "Health", "HealthValue", "CurrentHealth",
                             "HealthPercentage", "health", "Value" }) do
            local v = self.health[k]
            if v ~= nil then W("    health." .. k .. " = " .. tostring(v)) end
        end
    end
end

function DS5HealthProbe:f_AllDead()
    W(">>> AllDead 事件触发")
end

function DS5HealthProbe:f_IsUnderwater()
    W(">>> IsUnderwater 事件触发")
end

-- ── 通缉等级测试 ──
function DS5HealthProbe:TestFelony()
    local pawn = Safe(GetLocalPlayerEntityId)
    if not pawn then return end

    W("")
    W("=== 通缉等级测试 ===")

    local t = Safe(FelonyGetType, pawn)
    W("FelonyGetType(pawn) = " .. tostring(t))

    -- 试带不同参数
    for _, arg in ipairs({ 0, 1, 2, 3 }) do
        local v = Safe(FelonyGetType, pawn, arg)
        if v ~= nil then W("FelonyGetType(pawn, " .. arg .. ") = " .. tostring(v)) end
    end

    -- FelonySetHeat 的当前值（读不到，只能试写）
    W("FelonySetHeat 存在性: " .. tostring(type(FelonySetHeat) == "function"))
    W("FelonySystemEnable 存在性: " .. tostring(type(FelonySystemEnable) == "function"))
end

function DS5HealthProbe:In()
    self:TestFelony()
end

_compilerVersion = 4
