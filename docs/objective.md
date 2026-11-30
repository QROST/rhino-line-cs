# 离线爆破规则

ObjectiveProfile.Standard 是本子项目的候选游戏规则，以 60 Hz 运行。回合 120 秒，安放 3 秒，引信 35 秒，普通拆除 10 秒，有套件 5 秒。拾取和操作检查三维距离，分别为 44、64 个地图单位。爆点合法性由地图体积查询注入。地图几何不带规则常量。

每个 tick 先完成角色移动和本 tick 全部伤害，再将完整双方 roster 交给 DemolitionRound.Step。角色死亡立即中断操作，携带物落在死亡位置。附近存活 T 按距离再按稳定 ID 拾取。随后检查操作，持续按 Use 且位于同一爆点才能累积安放；已安放时离开范围、松键、死亡或换人都使拆除进度中断。进度中的合法拆除者优先。拆除完成优先于同 tick 引信到期；然后判定团队全灭，最后仅在未安放时判普通回合超时。安放完成当 tick 不计拆除进度。已安放且 T 全灭时由余下 CT 或引信继续结算。

RoundResult.TElimination 表示 T 通过消灭 CT 获胜，CTElimination 同理；双方同 tick 全灭且未安放为 Draw。回合结束后重复 Step 不更改结果。新回合创建独立 DemolitionRound，同时由 Match 层重建角色、装备和场景掉落物。tests/ObjectiveChecks 使用短计时检查边界。真实地图触发体、拾取物落地、HUD 及完整 Rhino 对局需要独立集成证据。
