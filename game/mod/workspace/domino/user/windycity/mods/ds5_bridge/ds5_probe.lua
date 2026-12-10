--[[
    DS5 函数探针
    ─────────────────────────────────────────────
    目的：不靠猜，直接问游戏"你到底暴露了哪些函数"。

    做法：
      1. 用 pcall 试探一大批候选函数名，记录哪些存在
      2. 对存在的函数，尝试用玩家 ID 调用，看返回什么
      3. 把结果全部写到文件

    输出：data_win64/logs/ds5_probe.txt
]]

DS5Probe = {}

local OUT = "../data_win64/logs/ds5_probe.txt"
local f = io.open(OUT, "w")
if not f then return end

local function W(s) f:write(tostring(s), "\n") f:flush() end

W("========================================")
W("DS5 Function Probe")
W("========================================")

-- 玩家 ID
local ok, pawn = pcall(GetLocalPlayerEntityId)
W("GetLocalPlayerEntityId: ok=" .. tostring(ok) .. " value=" .. tostring(pawn))
if not ok or not pawn then
    W("没有玩家实体，探针退出")
    f:close()
    return
end
W("")

-- 候选函数名：覆盖所有可能和"武器/血量/通缉/物品"相关的命名
local candidates = {
    -- 武器
    "GetCurrentWeapon", "GetEquippedWeapon", "GetActiveWeapon", "GetWeapon",
    "GetCurrentWeaponName", "GetWeaponName", "GetWeaponId", "GetCurrentWeaponId",
    "GetPlayerWeapon", "GetWeaponInHand", "GetHeldWeapon",
    "GetEquippedItem", "GetCurrentItem", "GetItemInHand",
    "GetEquippedItemName", "GetCurrentItemName",
    "GetEquippedItemNameAtWheelPos", "GetItemNameAtWheelPos",
    "GetItemAtWheelPos", "GetItemIdAtWheelPos",
    "GetWeaponAtWheelPos", "GetWeaponInSlot",
    "GetCurrentSlot", "GetActiveSlot", "GetSelectedSlot",
    -- 弹药
    "GetAmmo", "GetAmmoCount", "GetClipAmmo", "GetAmmoInClip",
    "GetReserveAmmo", "GetTotalAmmo", "GetClip", "GetCurrentAmmo",
    -- 血量
    "GetHealth", "GetPlayerHealth", "GetHealthPercentage",
    "GetPlayerHealthPercentage", "GetEntityHealth", "GetPawnHealth",
    "GetMaxHealth", "IsDead", "IsPlayerDead", "GetIsDead",
    -- 通缉
    "GetFelonyLevel", "GetWantedLevel", "GetCrimeLevel", "GetNotoriety",
    "GetHeat", "GetPlayerFelony", "GetReputation", "GetCurrentReputationState",
    "GetPlayerWantedLevel", "GetPoliceLevel",
    -- 物品
    "GetItemCount", "GetItemCountAtWheelPos", "IsInventoryItemInWheel",
    "IsItemInWheel", "GetInventory", "GetItems", "HasItem",
    -- 战斗
    "IsInCombat", "GetCombatState", "IsAiming", "IsPlayerAiming",
    "IsFiring", "IsShooting", "IsReloading",
    -- 通用
    "GetEntityName", "GetPlayerName", "GetLocalPlayerId", "GetLocalPlayerEntityId",
    "GetCurrentVehicleEntityId", "GetVehicleSpeed", "GetVehicleHealthPercentage",
}

W("=== 函数存在性探测 ===")
W("")

local found = {}
local missing = {}

for _, name in ipairs(candidates) do
    local fn = _G[name]
    if type(fn) == "function" then
        table.insert(found, name)
        W("[YES] " .. name)
    else
        table.insert(missing, name)
    end
end

W("")
W("存在 " .. #found .. " 个，缺失 " .. #missing .. " 个")
W("")

-- 对存在的函数逐个试调用
W("=== 调用结果 ===")
W("")

for _, name in ipairs(found) do
    local fn = _G[name]
    W("── " .. name .. " ──")

    -- 先试无参
    local ok0, r0 = pcall(fn)
    if ok0 then
        W("  () -> " .. tostring(r0))
    else
        W("  () -> ERROR: " .. tostring(r0))
    end

    -- 再试带 pawn
    local ok1, r1 = pcall(fn, pawn)
    if ok1 then
        W("  (pawn) -> " .. tostring(r1))
    else
        W("  (pawn) -> ERROR")
    end

    -- 武器轮盘位置
    for _, pos in ipairs({"Top","Right","Bottom","Left"}) do
        local ok2, r2 = pcall(fn, pawn, pos)
        if ok2 and r2 ~= nil then
            W("  (pawn, " .. pos .. ") -> " .. tostring(r2))
        end
    end

    W("")
end

W("=== 缺失的函数（供参考）===")
for _, name in ipairs(missing) do W("  " .. name) end

W("")
W("=== 全局环境里所有 Get* 函数 ===")
local all = {}
for k, v in pairs(_G) do
    if type(v) == "function" and (k:match("^Get") or k:match("^Is") or k:match("^Has")) then
        table.insert(all, k)
    end
end
table.sort(all)
for _, k in ipairs(all) do W("  " .. k) end

W("")
W("=== 完成 ===")

f:close()
