# 更新记录 · Changelog

## 0.22.23

### 浮空基地 0.22.23｜高架改建与船员救援

#### 高架营地
- 现在可以单独拆换任意一段平台、楼梯或蓝图。改错一段楼梯，不必拆掉楼上的营地。断口会自动补栏，接通后恢复通行。
- 新增下行梯、下行长梯和转角台。可以从高处向下搭 4 米或 8 米，转角后接回旧平台。工程师会优先从能走到的一侧施工。
- 新增「高架伸缩栈桥」。点蓝点固定起点，移动鼠标调整长度和左右偏移，再点一次放置。桥长 1.5～12 米，出口最多偏移 3 米。点桥面或扶手就能整座拆除。
- 高架建造范围扩展到包住船体和气囊的 162 米见方区域。修复宽平台边缘缺挂点、错半格时栏杆挡路，以及附近的斜放家具误阻拆除的问题。
- 拆除后失去支撑的建材会移到保留的平台或登梯入口。坐垫和隐形座位不再挡住通道。

#### 船员与生产
- 改善船上急救、搬运伤员、送床和起床。医护人员能走进房间、上楼到床边治疗。自动救援遇到无法到达的床位时会尝试其他床位。
- 修复起床后仍保持躺姿、航行时卧床队员和姓名显示错位的问题。
- 船载农田会随所在区域更新作物适应度、用水和产量，无需存档重读。
- 优化航行时的船员与建筑同步，减少批量建造、撤销和改建时的室内寻路重算。

建造菜单已分为舰体、甲板、机舱、高架和防御五类，均以「浮空堡垒」开头。升级前请备份存档。旧高架可以保留，拆掉唯一通路前请先安排好人员往返。

--------------------

### Sky Fortress 0.22.23 | Camp remodeling and crew rescue

#### Elevated camps
- Replace a platform, stairway or blueprint without taking down the camp above it. Railings close exposed edges and reopen when you reconnect the walkway.
- Add descending stairs in 4 m and 8 m drops, with landings for turns. Engineers can work from the accessible side of a gap.
- Bridge uneven gaps with the new adjustable footbridge (高架伸缩栈桥). Click a blue point, move the mouse to set the length and offset, then click again. Spans reach 1.5–12 m with up to 3 m of sideways offset. Select the deck or a handrail to remove the whole bridge.
- Build across a 162 m square around the hull and gas bags. Fixed missing snap points on wide platforms, railings across staggered joints and false demolition blocks from nearby angled furniture.
- Building Materials left without support move to a surviving platform or ladder entrance. Cushions and invisible seats no longer block paths.

#### Crew and production
- Medics can reach patients indoors, upstairs and in bed. Improved casualty transport and bed use. Rescuers will try another bed if they cannot reach the first one.
- Fixed crew staying in a sleeping pose after getting up and sleepers or name labels drifting during flight.
- Onboard farms now update crop suitability, water use and yield as the ship changes regions. No reload needed.
- Improved crew and building synchronization in flight. Batch construction, undo and remodeling trigger fewer indoor pathfinding updates.

The build menu now has five Sky Fortress categories for hull, deck, machinery, elevated camps and defense. Back up your save before updating. Keep your existing camp and plan an alternate route before removing its only access point.

## 0.22.12

### 浮空基地 Sky Fortress 0.22.12 | MeitouClient 0.53.0

#### 中文

- 修复轮机能囤积数百份燃料的问题。四台轮机各自最多储备 20 份，自动供油、船员搬运和手动加油都遵守这个上限。
- 船员会把正在送往轮机的燃料算在内。如果途中轮机已满，船员会取消补给，已取出的燃料留在背包里。
- 能源面板显示每台轮机的余油和上限。20/20+ 表示已存满 20 份，另有一份正在燃烧。

#### 旧档提示
升级前请备份存档。读取旧档时，每台轮机超过 20 份的整油会被移除，不会退回油库。正在燃烧的燃料和油库原有库存不受影响。

#### English

- Fixed a bug that let turbines stockpile hundreds of fuel units. Each of the four turbines now holds up to 20 spare units, whether supplied by the pump, crew hauling or manual transfers.
- Refuelling orders now account for deliveries already on the way. If a turbine fills up before a crew member arrives, any fuel they picked up stays in their inventory.
- The power panel now shows each turbine's stock and capacity. 20/20+ means 20 units in reserve and one more currently burning.

#### Existing saves
Back up your save before updating. When you load an older save, any whole fuel units above 20 per turbine are discarded. They are not returned to the fuel tank. Fuel already burning and fuel stored in the tank are unaffected.
