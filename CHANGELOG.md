# Changelog

## 0.6.24
- 自定义尾钩挂载注册进 `Encyclopedia.IndexLookup`（`Network/Share Definition Index`），联机出生时不再因 “not in Encyclopedia lookup” 抛异常
- 新增 `Visual/Template Key Contains`，按名字确定性挑选独立尾钩定义，避免不同机器选到不同模型
- 修复捐献者判定：先读 `TailHook.aircraft` 字段，再退回 `GetComponentInParent`
- 稳定版：出生收起 / 进近放下 / 触舰勾索 / 停稳收回，均在原版物理下验证通过

## 0.6.23 及更早
- 初版：Harmony 挂 `WeaponManager.InitializeWeaponManager` 增加 `Tail Hook` 挂载列
- 复用原版 `TailHook`，支持 `Hinge Aft/Height`、`Hook Length/Pitch`、`Nudge` 调参
- 模型来源改为扫描独立 `*_tailhook` 定义（`TailHook_Multirole1` 等）
