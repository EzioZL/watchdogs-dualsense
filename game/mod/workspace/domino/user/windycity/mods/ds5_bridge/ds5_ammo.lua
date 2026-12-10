--[[
    DS5 弹药差分武器识别
    ─────────────────────────────────────────────
    核心思路：不需要"当前武器"接口。

    每把枪的弹药量是独立计数的。
    扣一次扳机（或打空弹匣），只有手上那把枪的弹药会减少。
    对比"开火前"和"开火后"所有武器的弹药数，
    弹药变少的那把，就是当前手持的枪。

    这比"猜"精确得多，而且只用 GetItemCount（已确认存在）。

    局限：
      · 需要至少开一枪才能确认
      · 无限弹药/作弊模式下失效
      · 近战武器不消耗弹药
]]

DS5Ammo = {}

local OUT = "../data_win64/logs/ds5_ammo.txt"
local f = io.open(OUT, "w")
if not f then return end
local function W(s) f:write(tostring(s), "\n") f:flush() end

W("========================================")
W("DS5 Ammo Diff Probe")
W("========================================")

local ok, pawn = pcall(GetLocalPlayerEntityId)
W("pawn = " .. tostring(pawn))
if not ok or not pawn then f:close() return end
W("")

-- 从 TNT 的 Items.lua 里取出的武器 ID
-- 这里只列主要武器（去掉 MP/DLC 变体的重复）
local WEAPONS = {
    { id = "1236846365", name = "AssaultRifles.AK47" },
    { id = "1479791293", name = "SMGs.M1SMG" },
    { id = "1152216775", name = "Pistols.D50" },
    { id = "1317933865", name = "Pistols.1911.SpecOps" },
}

-- 探针：对每把已确认的武器，读它当前的物品计数
W("=== 武器弹药快照 ===")
W("")

local snapshot = {}
for _, w in ipairs(WEAPONS) do
    local okc, cnt = pcall(GetItemCount, pawn, w.id)
    if okc then
        snapshot[w.name] = cnt
        W(string.format("  %-28s id=%-12s count=%s", w.name, w.id, tostring(cnt)))
    else
        W(string.format("  %-28s id=%-12s ERROR:%s", w.name, w.id, tostring(cnt)))
    end
end

W("")
W("=== 说明 ===")
W("如果 count 返回的是弹药数，那么开火后对应数字会减少。")
W("如果返回的是 0 或 1（拥有/不拥有），那这个方法对武器不适用。")
W("")

-- 测试 GetItemCountAtWheelPos 对每个位置返回什么
W("=== 武器轮盘位置计数 ===")
for _, pos in ipairs({ "Top", "TopRight", "Right", "BottomRight",
                       "Bottom", "BottomLeft", "Left", "TopLeft" }) do
    local okp, cnt = pcall(GetItemCountAtWheelPos, pawn, pos)
    W(string.format("  %-12s -> %s", pos, okp and tostring(cnt) or "ERROR"))
end

W("")
W("=== IsInventoryItemInWheel 测试 ===")
for _, w in ipairs(WEAPONS) do
    local oki, r = pcall(IsInventoryItemInWheel, pawn, w.id)
    W(string.format("  %-28s -> %s", w.name, oki and tostring(r) or "ERROR"))
end

W("")
W("=== 完成 ===")
f:close()
