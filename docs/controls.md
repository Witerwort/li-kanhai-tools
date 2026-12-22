# 控件、选项与事件索引

配合 [功能手册](features.md) 使用。这里列出静态 XAML 控件、地图网页控件、运行时表单中可识别的标签及数据表注册项。内部名称用于定位源文件。隐藏项和条件项仅在对应状态出现。自动索引不能证明所有操作均已实机通过。
本次识别 764 项，包含重复页面中的同名操作和选项。


## src/Presentation/Formations/FormationEditorPage.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|UserControl|—|DragOver → Page_DragOver，Drop → Page_Drop|
|TextBox|PathBox|KeyDown → Path_KeyDown，ToolTip 可输入路径，或拖放 fixdataex.s14 到此页面|
|Button 选择文件|—|Click → Browse_Click|
|Button 重新载入|ReloadButton|Click → Reload_Click|
|Button 撤销|—|Click → Undo_Click|
|Button 保存修改|SaveButton|Click → Save_Click|
|Button 生成属性读取补丁|—|Click → Patch_Click|
|DataGrid|Formations|—|
|DataGridTextColumn ID|—|IsReadOnly True|
|DataGridTextColumn 阵型|—|IsReadOnly True|
|DataGridTextColumn 职责|—|IsReadOnly True|
|DataGridTextColumn 费用|—|—|
|DataGridTemplateColumn 远距离|—|—|
|CheckBox|—|Click → Ranged_Click|
|DataGridTextColumn 占领幅度3|—|—|
|DataGridTextColumn 占领幅度5|—|—|
|DataGridTextColumn 机动|—|—|
|DataGridTextColumn 攻军|—|—|
|DataGridTextColumn 攻城|—|—|
|DataGridTextColumn 破城|—|—|
|DataGridTextColumn 防御|—|—|

## src/Presentation/Map/MapTerrainPage.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|UserControl|—|—|
|Button 三维地图编辑|—|Click → Open3D_Click|
|Button 打开其他游戏目录|—|Click → Open_Click|

## src/Presentation/Regions/RegionCityComparisonWindow.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|Window 双城府域对比|—|—|
|ComboBox|CityABox|SelectionChanged → City_Changed|
|Button ⇄ 互换|SwapButton|Click → Swap_Click，ToolTip 交换城市A与城市B|
|ComboBox|CityBBox|SelectionChanged → City_Changed|
|DataGrid|LeftGrid|—|
|DataGridTextColumn 府|—|—|
|DataGridTextColumn 金钱|—|—|
|DataGridTextColumn 粮食|—|—|
|DataGridTextColumn 募兵|—|—|
|DataGridTextColumn 修改|—|—|
|DataGrid|RightGrid|—|
|DataGridTextColumn 府|—|—|
|DataGridTextColumn 金钱|—|—|
|DataGridTextColumn 粮食|—|—|
|DataGridTextColumn 募兵|—|—|
|DataGridTextColumn 修改|—|—|
|DataGrid|TotalsGrid|—|
|DataGridTextColumn 项目|—|—|
|DataGridTextColumn 城市 A|ATotalColumn|—|
|DataGridTextColumn 城市 B|BTotalColumn|—|
|DataGridTextColumn 差额 A − B|—|—|
|DataGridTextColumn 差额 / B|—|—|

## src/Presentation/Regions/RegionIncomePage.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|UserControl|—|—|
|Button 府目录|DirectoryToggle|Click → Directory_Click|
|Button 打开剧本|—|Click → Open_Click|
|Button 重新载入|—|Click → Reload_Click|
|Button 双城对比|CompareButton|Click → Compare_Click|
|Button 保存到剧本|SaveButton|Click → Save_Click|
|TextBox|SearchBox|TextChanged → Filter_Changed，ToolTip 搜索府名、都市圈或府编号|
|ComboBox|CityFilter|SelectionChanged → CityFilter_Changed|
|ListBox|RegionList|SelectionChanged → RegionList_Changed|
|ComboBox|MetricBox|SelectionChanged → Metric_Changed|
|ComboBoxItem 都市圈|—|—|
|ComboBoxItem 金钱|—|—|
|ComboBoxItem 粮食|—|—|
|ComboBoxItem 募兵|—|—|
|CheckBox 俯视|TopDownBox|Checked → View_Changed，Unchecked → View_Changed|
|CheckBox 动态|MotionBox|Checked → Motion_Changed，Unchecked → Motion_Changed|
|Button +|—|Click → ZoomIn_Click，ToolTip 放大|
|Button −|—|Click → ZoomOut_Click，ToolTip 缩小|
|Button 全图|—|Click → Fit_Click，ToolTip 回到全图|
|TextBox|GoldBox|TextChanged → Value_Changed|
|TextBox|FoodBox|TextChanged → Value_Changed|
|TextBox|TroopsBox|TextChanged → Value_Changed|
|Button 定位此府|—|Click → Focus_Click|
|Button 恢复此府|—|Click → ResetRegion_Click|
|Expander 批量调整筛选结果|—|—|
|ComboBox|BatchMode|—|
|ComboBoxItem 设置为固定数值|—|—|
|ComboBoxItem 按百分比缩放（100 = 不变）|—|—|
|TextBox|BatchGold|—|
|TextBox|BatchFood|—|
|TextBox|BatchTroops|—|
|Button 应用到筛选结果|BatchButton|Click → Batch_Click|
|Button 撤销|UndoButton|Click → Undo_Click|
|Button 恢复全部|ResetAllButton|Click → ResetAll_Click|

## src/Presentation/Roster/RosterPicker.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|ToggleButton|Toggle|—|

## src/Presentation/Settings/AllianceAdvancedWindow.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|Window 败军归途 · 高级设置|—|—|
|Button 恢复默认|ResetButton|Click → Reset_Click|
|Button 确认|ConfirmButton|Click → Confirm_Click|
|Button 取消|CancelButton|Click → Cancel_Click|
|TextBox|StarScoreBox|—|
|TextBox|MaxHopsBox|—|
|TextBox|QuotaPercentBox|—|
|TextBox|SoldiersBox|—|
|TextBox|WoundedBox|—|

## src/Presentation/Settings/AlliancePlayWindow.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|Window 败军归途 · 分配示例|—|—|

## src/Presentation/Shell/MainWindow.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|FluentWindow 🌰看海工具|—|—|
|Button 检查更新|CheckUpdateButton|Click → CheckUpdates_Click|
|Button 一键更新|InstallUpdateButton|Click → InstallUpdate_Click|
|Button ⚙  游戏主程序|GameNav|Click → GameNav_Click|
|Button ◉  弹幕查询|BiliNav|Click → BiliNav_Click|
|Button ▤  战绩监控|RecordNav|Click → RecordNav_Click|
|Button ▦  阵型编辑器|FormationNav|Click → FormationNav_Click|
|Button ✦  战法制作|TacticNav|Click → TacticNav_Click|
|Button ◇  府域产出|RegionIncomeNav|Click → RegionIncomeNav_Click|
|Button ▧  地图修改|MapTerrainNav|Click → MapTerrainNav_Click|
|Button ◇  个性编辑|PersonalityNav|Click → PersonalityNav_Click|
|Button ♙  武将编辑|OfficerNav|Click → OfficerNav_Click|
|Button ☆  娱乐功能|EntertainmentNav|Click → EntertainmentNav_Click|
|Button ◈  战局实时编辑|LiveOfficerNav|Click → LiveOfficerNav_Click|
|Button 保存并应用|—|Click → Save_Click|
|Button 刷新状态|RefreshStateButton|Click → Refresh_Click|
|Button 启动游戏|—|Click → StartGame_Click|
|Button 打开战绩监控|—|Click → RecordNav_Click|
|TextBox|ExeBox|IsReadOnly True|
|Button 选择 EXE|—|Click → ChooseExe_Click|
|Button 重建备份|—|Click → Rebaseline_Click|
|ToggleSwitch|AdjacencySwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|HookSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|YangpingSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|HeartSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|PolicySwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|Button 格子…|—|Click → PolicyCapacity_Click|
|Button 权重…|—|Click → PolicyWeights_Click|
|ToggleSwitch|GateSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|FakeNewsSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|Button 曲线…|—|Click → FakeNewsCurve_Click|
|ToggleSwitch|TradePrioritySwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|MufuSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|TooltipSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|CustomSuccessionSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|SpeedFourSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|DamageRepairSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|GateGarrisonSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|BattlefieldSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|CustomTraits28Switch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|ObserverSaveSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|AllianceSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|Button 高级…|AllianceAdvancedButton|Click → AllianceAdvanced_Click，ToolTip 调整评分、距离、人数比例和士兵、伤兵|
|Button 示例…|AlliancePlayButton|Click → AlliancePlay_Click，ToolTip 按当前设置查看分配示例，不改变游戏。|
|Button 诊断|AllianceDiagnosticsButton|Click → AllianceDiagnostics_Click，ToolTip 游戏退出前读取两阶段结算诊断，打开已归档的中文日志。|
|ToggleSwitch|CustomOfficerSelectionSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|Button ＋|EffectAdd|Click → EditEffect，ToolTip 新增绑定|
|Button 检查来源|—|Click → CheckEffects|
|Button 撤销|EffectUndo|Click → UndoEffect，ToolTip 撤销上一步绑定修改|
|Button 全部还原|—|Click → DiscardEffects，ToolTip 仅还原本区未应用的修改|
|ComboBox|EffectNumber|SelectionChanged → NumberSelected，ToolTip 仅列已支持可用编号，新增时预选最小编号。040 保留原配转换，其他空位按可用效果选择。|
|ComboBox|EffectBehavior|SelectionChanged → BehaviorSelected，ToolTip {Binding SelectedItem.ValueHint, RelativeSource={RelativeSource Self}}|
|Button 确定|StageButton|Click → StageEffect|
|Button 取消|—|Click → CancelEffect|

## src/Presentation/Tactics/EffectGuideWindow.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|Window 效果量设置说明|—|—|
|DataGrid|GuideGrid|IsReadOnly True|
|DataGridTextColumn ID|—|—|
|DataGridTextColumn 效果|—|—|
|DataGridTextColumn 效果量含义|—|—|
|DataGridTextColumn 现有数值参考|—|—|
|DataGridTextColumn 基准期间|—|—|
|DataGridTextColumn 游戏数据示例（量 / 期间 / 范围）|—|—|
|DataGridTextColumn 范围含义|—|—|
|Button 关闭|—|Click → Close_Click|

## src/Presentation/Tactics/TacticMakerPage.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|UserControl|—|Loaded → Page_Loaded，DragOver → Page_DragOver，Drop → Page_Drop|
|TextBox|PathBox|KeyDown → Path_KeyDown，TextChanged → Path_TextChanged，ToolTip 输入路径按回车打开，或拖入 fixdataex.s14。重新载入只读取当前文档。|
|Button 选择文件|BrowseButton|Click → Browse_Click|
|Button 重新载入|ReloadButton|Click → Reload_Click|
|Button 撤销|—|Click → Undo_Click|
|Button 刷新预览|RefreshPreviewButton|Click → RefreshPreview_Click|
|Button 导入标题图|—|Click → ImportTitle_Click|
|Button 导出 PNG|ExportPngButton|Click → ExportPng_Click|
|Button 保存到共享剧本|SaveButton|Click → Save_Click|
|Button 只写标题贴图|SaveTextureOnlyButton|Click → SaveTextureOnly_Click|
|TextBox|NameBox|TextChanged → Name_TextChanged，MaxLength 4，ToolTip 战法名称，最多 4 个字|
|TextBox|PinyinBox|ToolTip 可选；留空则由游戏自行显示|
|ComboBox|PaletteBox|SelectionChanged → Palette_SelectionChanged|
|ComboBox|TitleEffectBox|SelectionChanged → TitleEffect_SelectionChanged，ToolTip 静态效果直接画进标题图，不改变战法战斗效果；按 4 个 256px 字格分别生成。|
|ComboBox|CategoryBox|SelectionChanged → Field_SelectionChanged|
|ComboBox|AbilityBox|SelectionChanged → Field_SelectionChanged|
|CheckBox 可对据点使用|TargetBaseCheck|Checked → Field_CheckedChanged，Unchecked → Field_CheckedChanged|
|ComboBox|BaseTacticBox|SelectionChanged → Field_SelectionChanged|
|ComboBox|SlotBox|SelectionChanged → Field_SelectionChanged|
|Button 清空选中槽位|DeleteSlotButton|Click → DeleteSlot_Click，ToolTip 把选中的空槽恢复为原始占位记录；直接覆盖原文件，不生成备份|
|CheckBox 仅改名称和拼音（保留基础记录效果）|KeepTemplateCheck|—|
|CheckBox 同时写入游戏贴图（512×128 + 1024×256）|ApplyTextureCheck|ToolTip 从当前共享剧本自动定位 0002/ScreenLayout.rdb，直接写入大小标题图，不生成备份；需要先退出游戏。|
|Button 效果量说明…|—|Click → EffectGuide_Click，ToolTip 查看不同效果的效果量基准、期间是否可填、推荐范围和游戏内示例|
|ComboBox|Effect1Box|SelectionChanged → Field_SelectionChanged|
|NumberBox|Effect1ValueBox|Minimum 0，Maximum 255|
|NumberBox|Effect1DurationBox|Minimum 0，Maximum 63，ToolTip 属性增减、混乱、止步、挑衅、著火和全状态异常使用基准期间，单位为天（0–63）。软件自动换算内部数值。|
|ComboBox|Effect1RangeBox|SelectionChanged → Field_SelectionChanged|
|ComboBox|Effect2Box|SelectionChanged → Field_SelectionChanged|
|NumberBox|Effect2ValueBox|Minimum 0，Maximum 255|
|NumberBox|Effect2DurationBox|Minimum 0，Maximum 63，ToolTip 属性增减、混乱、止步、挑衅、著火和全状态异常使用基准期间，单位为天（0–63）。软件自动换算内部数值。|
|ComboBox|Effect2RangeBox|SelectionChanged → Field_SelectionChanged|

## F07 · map-3d-editor/static/index.html

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|查看 button|inspect|—|
|地形＋贴图 button|terrain|—|
|仅贴图 button|material|—|
|府域 button|area|—|
|抬高 button|raise|—|
|降低 button|lower|—|
|平滑 button|smooth|—|
|据点 button|site|—|
|近景 button|detailView|—|
|全图 button|overview|—|
|恢复原始地图 button|resetMap|—|
|范围显示 select|territoryMode|—|
|府域范围 option|1|value=1|
|都市圈范围 option|2|value=2|
|关闭范围 option|0|value=0|
|府域与都市圈着色 input checkbox|territoryFill|—|
|当前府域所属都市 select|regionCity|—|
|暂存都市圈 button|applyRegionCity|—|
|恢复原归属 button|restoreRegionCity|—|
|目标地形 select|terrain|—|
|原版地表材质 select|nativeMaterial|—|
|所属府域 select|area|—|
|拖动框选府域格子 input checkbox|boxAreas|—|
|格子半径  input range|tileRadius|min=0 max=8 value=0|
|多选格子后统一修改 input checkbox|batchMode|—|
|应用（0 格） button|applyBatch|disabled=None|
|清空选区 button|clearBatch|—|
|高度笔刷半径  input range|heightRadius|min=3 max=150 value=25|
|高度笔刷强度 input number|heightAmount|min=1 max=500 value=30|
|撤销上次高度笔触 button|undoStrokeBtn|—|
|当前据点 select|siteChoice|—|
|定位 button|locateSite|—|
|移动到选格 button|moveSite|—|
|删除后接收府域 select|siteReplacement|—|
|同时删除该都市圈的全部府 input checkbox|deletePrefectures|—|
|将可通行地块分给相邻府域 input checkbox|splitDeletedArea|checked=None|
|删除据点 button|deleteSite|—|
|按名称、编号或都市圈筛选 input search|siteFilter|—|
|多选据点（Ctrl 或 Shift） select|batchSiteChoice|—|
|选中当前都市圈 button|selectCircle|—|
|清空 button|clearSites|—|
|批量删除的接收府域 select|batchReplacement|—|
|改挂到都市圈 select|deleteCity|—|
|预览批量删除 button|batchDeleteSites|—|
|改挂到所选都市圈 button|batchReassignSites|—|
|按道路与地形重划所选府域 button|batchPartition|—|
|当前都市圈的目标府数 input number|targetPrefectures|min=1 max=100 value=8|
|补足府数并预览划界 button|fillPrefectures|—|
|input number|regionGold|min=0 max=65535 step=1|
|input number|regionFood|min=0 max=65535 step=1|
|input number|regionTroops|min=0 max=65535 step=1|
|应用于当前据点 button|applySiteIncome|—|
|应用于批量选中据点 button|applyBatchIncome|—|
|新增据点名称 input|siteName|—|
|据点类型 select|siteKind|—|
|府 option|15|value=15|
|都市 option|16|value=16|
|关隘 option|17|value=17|
|所属都市 select|siteCity|—|
|在选格新增 button|addSite|—|
|当前都市的连接目标 select|sitePair|—|
|建立城市对 button|linkSite|—|
|移除城市对 button|unlinkSite|—|
|撤销上次据点操作 button|undoSite|—|
|重做据点操作 button|redoSite|—|
|工程或测试包名称 input|exportName|value=3D地图测试-01|
|据点改动的目标剧本编号 input number|scenarioNumber|min=0 max=198 value=1|
|保存到游戏目录 button|saveGame|—|
|包含修改记录.json 的目录 input text|recoveryFolder|—|
|核对并继续覆盖 button|resumeGameSave|—|
|保存编辑工程 button|saveDraft|—|
|按名称读取工程 button|loadDraft|—|
|导出独立测试包 button|exportBtn|—|
|导出地图设计 button|exportDesign|—|
|保存原始地图副本 button|exportOriginal|—|
|显示逻辑六角格线 input checkbox|gridVisible|—|
|标记水陆不一致 input checkbox|waterMismatch|—|
|显示河流和水域 input checkbox|waterVisible|checked=None|
|水面标高（预览） input number|waterLevel|min=0 max=7000 step=5 value=300|
|原版近景地表细节 input checkbox|grassDetail|checked=None|
|城市、府、关隘与港口 input checkbox|facilityVisible|checked=None|
|林木、草丛与农田 input checkbox|plantVisible|checked=None|
|山崖、山石与地图建筑 input checkbox|propVisible|checked=None|
|道路与地表贴花 input checkbox|decalVisible|checked=None|
|画面曝光  input range|exposure|min=0.5 max=3 step=0.05 value=1.45|
|X input number|jumpX|min=0 max=219 value=140|
|Y input number|jumpY|min=0 max=219 value=63|
|定位格子 button|jumpBtn|—|
|高度增减 input number|delta|min=-500 max=500 step=5 value=0|
|暂存单格 button|applyBtn|—|
|撤销此格 button|undoBtn|—|
|游戏目录 input|gamePath|—|
|读取此目录 button|openBtn|—|
|水平偏移 input number|shiftX|min=-80 max=80 value=-18|
|垂直偏移 input number|shiftY|min=-80 max=80 value=8|
|取消 button|cancel|value=cancel|
|确认 button|decisionApply|value=apply|

## F11 · LiveCatalog.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|全局信息|Global|按当前战局选择记录，查看可编辑状态|
|势力|Force|按当前战局选择记录，查看可编辑状态|
|势力外交|Diplomacy|按当前战局选择记录，查看可编辑状态|
|军团|Corps|按当前战局选择记录，查看可编辑状态|
|城市|City|按当前战局选择记录，查看可编辑状态|
|关隘|Gate|按当前战局选择记录，查看可编辑状态|
|区域|Region|按当前战局选择记录，查看可编辑状态|
|建筑|Building|按当前战局选择记录，查看可编辑状态|
|宝物|Treasure|按当前战局选择记录，查看可编辑状态|
|部队|Army|按当前战局选择记录，查看可编辑状态|
|战法书库存|TacticBook|按当前战局选择记录，查看可编辑状态|
|战法书目录|TacticBookDefinition|按当前战局选择记录，查看可编辑状态|
|外国|Foreign|按当前战局选择记录，查看可编辑状态|
|外国 · 势力交易进度|ForeignTrade|按当前战局选择记录，查看可编辑状态|
|登陆数据 · 自建武将|RegisteredOfficer|按当前战局选择记录，查看可编辑状态|
|登陆数据 · 自建个性|RegisteredTrait|按当前战局选择记录，查看可编辑状态|
|其它 · 地区|GeographicRegion|按当前战局选择记录，查看可编辑状态|
|其它 · 州|State|按当前战局选择记录，查看可编辑状态|
|其它 · 地形|Terrain|按当前战局选择记录，查看可编辑状态|
|其它 · 建筑定义|Facility|按当前战局选择记录，查看可编辑状态|
|其它 · 阵型|Formation|按当前战局选择记录，查看可编辑状态|
|其它 · 战法|Tactic|按当前战局选择记录，查看可编辑状态|
|其它 · 国号|Kingdom|按当前战局选择记录，查看可编辑状态|
|其它 · 官爵|Rank|按当前战局选择记录，查看可编辑状态|
|其它 · 官职|Post|按当前战局选择记录，查看可编辑状态|
|其它 · 主义|Doctrine|按当前战局选择记录，查看可编辑状态|
|其它 · 政策|Policy|按当前战局选择记录，查看可编辑状态|
|其它 · 固定个性|Trait|按当前战局选择记录，查看可编辑状态|
|其它 · 政策效果|PolicyEffect|按当前战局选择记录，查看可编辑状态|
|其它 · 地利|Advantage|按当前战局选择记录，查看可编辑状态|
|其它 · 外国技术|ForeignTechnology|按当前战局选择记录，查看可编辑状态|

## src/Presentation/Records/NativeRecordPreview.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|启用抓捕探针（capture_hook）|Content|第 45 行|
|调试模式（保存完整快照，占用更多空间）|Content|第 50 行|
|默认精简，仅保留战绩与必要证据。模式在下次开始记录时生效。|ToolTip|第 51 行|
|↻ 读取战绩|Content|第 78 行|
|↓ 导出 Excel|Content|第 79 行|
|保存采集设置|Content|第 80 行|
|开始记录|Content|第 81 行|
|停止记录|Content|第 82 行|
|未找到本库备份|Header|第 354 行|

## src/Presentation/Records/NativeRecordPreview.Layout.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|浏览…|Content|第 77 行|
|管理 ▾|Content|第 96 行|
|运行审计|Header|第 98 行|
|修复战绩…|Header|第 99 行|
|删除整局…|Header|第 100 行|
|精简本局并回收空间…|Header|第 101 行|
|管理数据库备份|Header|第 102 行|
|正在读取…|Header|第 103 行|
|七页查询|Header|第 200 行|
|战绩表|Header|第 211 行|
|采集设置|Header|第 239 行|
|↻ 刷新诊断|Content|第 299 行|
|状态与日志|Header|第 308 行|

## src/Presentation/Records/NativeRecordPreview.Table.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|删除选中记录…|Content|第 64 行|
|切换综合战绩和击破排行，按列名排序|ToolTip|第 102 行|
|每页行数，点击列名排序|ToolTip|第 133 行|
|上一页|AddPageButton|第 148 行|
|下一页|AddPageButton|第 149 行|
|＋ 添加条件|Content|第 356 行|
|重置|Content|第 383 行|

## src/Presentation/Bili/NativeBiliPreview.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|本次允许抖音资源指令|Content|第 41 行|
|默认只查询。勾选后还需开启相应的加兵、加钱或加粮功能，断开时自动取消。|ToolTip|第 42 行|
|连接直播间|Content|第 74 行|
|断开|Content|第 75 行|
|打开悬浮字幕|Content|第 76 行|
|弹幕与字幕设置|Content|第 77 行|
|关闭悬浮字幕|Content|第 343 行|

## src/Presentation/Bili/NativeBiliPreview.Layout.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|B站|直播平台 · ComboBox|第 70 行|
|抖音|直播平台 · ComboBox|第 70 行|
|B站直播间号或 live.bilibili.com 链接|ToolTip|第 85 行|
|查看命令格式|ToolTip|第 92 行|
|刷新弹幕页|ToolTip|第 96 行|
|弹幕消息|Header|第 128 行|
|清空|Content|第 146 行|
|导出 CSV|Content|第 149 行|
|接收时间|Header|第 169 行|
|观众|Header|第 173 行|
|弹幕内容|Header|第 177 行|
|游戏与指令|Header|第 184 行|
|刷新进程|Content|第 213 行|
|输入弹幕指令测试|ToolTip|第 228 行|
|执行|Content|第 230 行|
|查看城市冷却|Content|第 240 行|
|重置冷却|Content|第 244 行|
|悬浮字幕|Header|第 252 行|
|运行日志|Header|第 279 行|
|重新自检|Content|第 290 行|
|日志目录|Content|第 293 行|
|清空日志|Content|第 296 行|

## src/Presentation/Bili/NativeBiliSettingsWindow.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|启用城市冷却|Content|第 69 行|
|关闭城市冷却并保存后，会清除已保存的城市冷却计时。|Hint|第 73 行|
|数据库留空时沿用自动查找；存档名留空时查询最新存档。战绩查询只读。|Hint|第 80 行|
|分两栏显示|Content|第 100 行|
|颜色使用 #RRGGBB 格式；大小与间距保存后在下次打开字幕时应用。|Hint|第 106 行|
|弹幕功能设置|Title|第 111 行|
|取消|Content|第 129 行|
|保存设置|Content|第 132 行|
|浏览…|Content|第 164 行|
|选择战绩数据库|Title|第 169 行|
|选择…|Content|第 257 行|

## src/Native/Records/Interaction/RecordQueryTableBuilder.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|势力|Text|第 43 行|
|君主|Text|第 44 行|
|官职|Text|第 45 行|
|当前城池|NumberRange|第 46 行|
|最大城池|NumberRange|第 47 行|
|状态|Text|第 48 行|
|君主变化链|Text|第 49 行|
|武将|Text|第 74 行|
|现势力|Text|第 75 行|
|变化次数|NumberRange|第 77 行|
|伤害造成|NumberRange|第 103 行|
|伤害承受|NumberRange|第 104 行|
|单挑次数|NumberRange|第 105 行|
|单挑对手|Text|第 106 行|
|抓捕次数|NumberRange|第 107 行|
|抓捕对象|Text|第 108 行|
|被抓次数|NumberRange|第 109 行|
|被谁抓|Text|第 110 行|
|攻城|NumberRange|第 111 行|
|攻关|NumberRange|第 112 行|
|击杀|NumberRange|第 113 行|
|阵亡|NumberRange|第 114 行|
|击破敌队|武将战绩筛选|第 115 行|
|自队覆灭|武将战绩筛选|第 115 行|
|助攻|武将战绩筛选|第 115 行|
|出征次数|武将战绩筛选|第 115 行|
|擒王|武将战绩筛选|第 115 行|
|灭国|武将战绩筛选|第 115 行|
|净伤害|武将战绩筛选|第 115 行|
|战损比|武将战绩筛选|第 115 行|
|单挑胜率|武将战绩筛选|第 115 行|
|最长连胜|武将战绩筛选|第 115 行|
|击破对手|武将战绩筛选|第 115 行|
|击破比|武将战绩筛选|第 115 行|
|击破排名|武将战绩筛选|第 115 行|
|击破排行|武将战绩视图|第 137 行|
|类型|Choice|第 180 行|
|城市|Text|第 181 行|
|武将甲|Text|第 182 行|
|武将乙|Text|第 183 行|
|生涯|Text|第 184 行|
|镇压武将|Text|第 208 行|
|辅佐部队|Text|第 209 行|
|原势力|Text|第 210 行|
|新势力|Text|第 211 行|
|抓获武将|Text|第 212 行|
|当前所属势力|Text|第 236 行|
|换手次数|NumberRange|第 237 行|
|势力变化链|Text|第 238 行|
|城市/关隘|Text|第 267 行|
|受到兵力|NumberRange|第 268 行|
|受到耐久|NumberRange|第 269 行|
|造成伤害|NumberRange|第 270 行|
|受伤次数|NumberRange|第 271 行|

## src/Presentation/Roster/RosterEditDialog.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|保存到文件|CreateButton|第 38 行|
|还原表单|CreateButton|第 41 行|
|还原通用设置|CreateButton|第 45 行|
|基本|Section|第 69 行|
|姓名与人物|Group|第 70 行|
|姓|TextField|第 73 行|
|名|TextField|第 74 行|
|字|TextField|第 75 行|
|性别|ChoiceInput|第 77 行|
|能力|Group|第 79 行|
|个性|Group|第 81 行|
|个性|SlotFields|第 82 行|
|主义与政策|Group|第 84 行|
|主义|ChoiceInput|第 85 行|
|政策|ChoiceInput|第 86 行|
|施政等级|NumericField|第 87 行|
|战法|Group|第 88 行|
|战法|SlotFields|第 90 行|
|阵型|Group|第 91 行|
|个人|Section|第 97 行|
|生平与相性|Group|第 98 行|
|头像资源 ID|NumericField|第 99 行|
|相性|NumericField|第 100 行|
|生年|NumericField|第 101 行|
|卒年|NumericField|第 102 行|
|登场年|NumericField|第 103 行|
|人物关系|Group|第 104 行|
|父亲|ChoiceInput|第 105 行|
|母亲|ChoiceInput|第 106 行|
|配偶|ChoiceInput|第 107 行|
|亲爱武将|RelationGroup|第 108 行|
|厌恶武将|RelationGroup|第 109 行|
|内心|Group|第 111 行|
|家族关系|Group|第 130 行|
|家族／血缘组|NumericField|第 131 行|
|结义组编号|NumericField|第 132 行|
|列传|Group|第 138 行|
|列传|TextField|第 139 行|
|家族与导入设置|Group|第 140 行|
|导入相性参考|ChoiceInput|第 143 行|
|记录格式版本|NumericField|第 145 行|
|剧本身份|Group|第 149 行|
|家族组|NumericField|第 150 行|
|身份码|NumericField|第 152 行|
|所属势力 ID|NumericField|第 153 行|
|所在城市 ID|NumericField|第 154 行|
|官职 ID|NumericField|第 155 行|
|忠诚字段|NumericField|第 156 行|
|拼音名|TextField|第 157 行|
|人物类型|ChoiceInput|第 226 行|
|1–5 对应 -20、-10、0、+10、+20|ToolTip|第 395 行|
|保存固定内心|Content|第 411 行|
|进入游戏后由固定内心功能读取|ToolTip|第 412 行|

## src/Presentation/Roster/RosterPersonalityGrid.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|编号|Header|第 94 行|
|撤回新建个性|Content|第 259 行|
|删除选中个性|Content|第 260 行|

## src/Modules/Roster/RosterLayouts.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|姓|Field|第 55 行|
|名|Field|第 56 行|
|字|Field|第 57 行|
|性别|Field|第 58 行|
|人物类型|Field|第 59 行|
|个性|Field|第 65 行|
|主义|Field|第 66 行|
|政策|Field|第 67 行|
|施政等级|Field|第 68 行|
|战法|Field|第 69 行|
|阵型|Field|第 70 行|
|头像资源 ID|Field|第 75 行|
|相性|Field|第 76 行|
|生年|Field|第 77 行|
|卒年|Field|第 78 行|
|结义组编号|Field|第 85 行|
|列传|Field|第 92 行|
|家族／血缘组|Field|第 93 行|
|导入相性参考|Field|第 94 行|
|记录格式版本|Field|第 95 行|
|类型派生|Field|第 99 行|
|登场年|Field|第 100 行|
|内心|Field|第 101 行|
|家族组|Field|第 102 行|
|身份码|Field|第 103 行|
|所属势力 ID|Field|第 104 行|
|所在城市 ID|Field|第 105 行|
|官职 ID|Field|第 106 行|
|忠诚字段|Field|第 107 行|
|拼音名|Field|第 108 行|
|名称|new|第 166 行|
|触发条件 1|new|第 167 行|
|触发条件 2|new|第 168 行|
|条件参数|new|第 170 行|
|效果 1|new|第 172 行|
|数值 1|new|第 172 行|
|效果 2|new|第 173 行|
|数值 2|new|第 173 行|
|类型|new|第 175 行|
|条件 1 扩展|new|第 176 行|
|条件 2 扩展|new|第 185 行|
|适用标志|new|第 186 行|
|说明|new|第 189 行|
|条件 2 扩展（只读）|new|第 191 行|
|拼音|new|第 193 行|

## src/Modules/Settings/Rules/SettingsGuard.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|薄战纵猎|E1|战斗，第 7 行|
|突骑训射|E2|战斗，第 7 行|
|试射比弩|E3|战斗，第 7 行|
|禁卫统御|E4|战斗，第 7 行|
|傅籍谪戍|E5|战斗，第 8 行|
|持戈向边|E6|战斗，第 8 行|
|宿卫亲军|E7|战斗，第 8 行|
|军械统制|E8|战斗，第 8 行|
|舟师伐渡|E9|支援，第 9 行|
|演武治军|E10|支援，第 9 行|
|屯田渠犁|E11|支援，第 9 行|
|均输筑仓|E12|支援，第 9 行|
|土木工法|E13|支援，第 9 行|
|舟车创制|E14|支援，第 9 行|
|猛火制法|E19|谋略，第 10 行|
|城防制备|E20|谋略，第 10 行|
|画疆墨守|E21|谋略，第 10 行|
|烽火连劫|E22|谋略，第 10 行|
|纵横捭阖|E23|谋略，第 10 行|
|依山据险|E24|谋略，第 10 行|
|募兵军制|E28|内政，第 11 行|
|休养生息|E29|内政，第 11 行|
|宵禁律令|E30|内政，第 11 行|
|材士练兵|E31|内政，第 11 行|
|瓮城筑法|E32|内政，第 11 行|
|王政律令|E37|人事，第 12 行|
|政简刑清|E38|人事，第 12 行|
|守时力民|E39|人事，第 12 行|
|生聚教训|E40|人事，第 12 行|
|本草医道|E41|人事，第 12 行|
|一夜良城|E42|人事，第 12 行|
|幕府协同|E43|人事，第 12 行|

## src/Presentation/Roster/RosterPage.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|清除全部固定内心|CreateButton|第 84 行|
|清除当前账号自建武将档中的固定内心。|ToolTip|第 85 行|
|按名称或编号搜索|ToolTip|第 91 行|
|删除选中个性|CreateButton|第 103 行|
|撤销删除|CreateButton|第 104 行|
|删除选中武将|CreateButton|第 108 行|
|选择游戏根目录|CreateButton|第 142 行|
|选择剧本（编号、名称和文件名）|ToolTip|第 145 行|
|手动配置|Content|第 151 行|
|重新载入|CreateButton|第 169 行|
|保存到文件|CreateButton|第 231 行|
|还原改动|CreateButton|第 232 行|
|选择按武将名或头像资源编号命名的 PNG/JPG 图库|Title|第 280 行|
|在独立文件夹保存 V 大兼容副本|Title|第 331 行|
|选择包含 0010_SC 和 Profile 的曲海游戏根目录|Title|第 367 行|
|选择共享剧本|Title|第 376 行|
|选择武将所在剧本|Title|第 385 行|
|正在预读剧本名称…|ToolTip|第 459 行|
|选择游戏账号的 Saves 文件夹|Title|第 478 行|

## src/Presentation/Roster/RosterPage.Selection.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|保存到文件|CreateButton|第 390 行|
|撤销删除|CreateButton|第 392 行|

## src/Presentation/Roster/RosterRelationsPicker.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|确定|CreateButton|第 50 行|
|取消|CreateButton|第 53 行|

## src/Presentation/Live/LiveOfficerPage.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|应用到当前战局|MakeButton|第 81 行|
|重新读取武将|MakeButton|第 82 行|
|安排登场／归属|MakeButton|第 89 行|
|刷新进程|CreateButton|第 117 行|
|读取战局|MakeButton|第 118 行|
|武将|CreateButton|第 119 行|
|战局数据表|CreateButton|第 120 行|
|按姓名、编号或城市搜索|ToolTip|第 143 行|
|载入／生成内心|CreateButton|第 370 行|

## src/Presentation/Live/EntertainmentPage.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|人物全随机|Section|第 58 行|
|人物关系|Section|第 59 行|
|因果与复仇|Section|第 60 行|
|编号|DataGridTextColumn|第 124 行|
|武将|DataGridTextColumn|第 125 行|
|所在位置|DataGridTextColumn|第 126 行|
|状态|DataGridTextColumn|第 127 行|
|被亲爱人数|DataGridTextColumn|第 128 行|
|被谁亲爱（完整名单）|DataGridTextColumn|第 129 行|
|被厌恶人数|DataGridTextColumn|第 130 行|
|被谁厌恶（完整名单）|DataGridTextColumn|第 131 行|
|随机补满亲爱和厌恶|Content|第 143 行|
|读取当前关系表|Content|第 144 行|

## src/Presentation/Live/EntertainmentPage.Random.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|高级|Content|第 65 行|
|下限|TextBox|第 96 行|
|上限|TextBox|第 97 行|
|浮动幅度|TextBox|第 98 行|
|浮动下限|TextBox|第 99 行|
|浮动上限|TextBox|第 100 行|
|历史武将|Choice|第 144 行|
|自建武将|Choice|第 145 行|
|排除|Header|第 256 行|
|编号|GridViewColumn|第 270 行|
|姓名|GridViewColumn|第 271 行|
|类别|GridViewColumn|第 272 行|
|状态|GridViewColumn|第 273 行|
|所在位置|GridViewColumn|第 274 行|
|排除武将|Content|第 344 行|
|重新读取|Content|第 345 行|
|清空排除|Content|第 346 行|
|按编号或姓名搜索排除名单|TextBox|第 366 行|
|能力|CheckBox|第 383 行|
|原值浮动|ComboBox|第 383 行|
|全随机|ComboBox|第 383 行|
|政策与主义|CheckBox|第 384 行|
|个性|CheckBox|第 385 行|
|保持颜色|ComboBox|第 385 行|
|保持数量|ComboBox|第 385 行|
|自定数量|ComboBox|第 385 行|
|战法|CheckBox|第 386 行|
|阵型|CheckBox|第 387 行|
|内心|CheckBox|第 388 行|
|政策|Choice|第 389 行|
|主义|Choice|第 390 行|
|施政等级|Choice|第 391 行|
|物资偏好|Choice|第 398 行|
|开始随机|Content|第 426 行|

## src/Presentation/Live/EntertainmentPage.Karma.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|启用因果与复仇|Choice|第 21 行|
|并肩作战|Choice|第 22 行|
|击破结仇|Choice|第 23 行|
|助攻结怨|Choice|第 24 行|
|为友复仇|Choice|第 25 行|
|关系反转|Choice|第 26 行|
|动态替换|Choice|第 27 行|
|自然消退|Choice|第 28 行|
|满值允许替换|Choice|第 29 行|
|死亡释放动态位置|Choice|第 30 行|
|暂停|KarmaButton|第 79 行|
|高级|KarmaButton|第 81 行|
|另立起点|KarmaButton|第 88 行|
|仇敌交战微调|Choice|第 357 行|
|分值预设|ComboBox|第 362 行|
|应用设置|KarmaButton|第 371 行|
|恢复推荐值|KarmaButton|第 372 行|
|还原|KarmaButton|第 379 行|
|原有关系|Choice|第 403 行|
|人物恩怨|TabButton|第 413 行|
|搭档榜|TabButton|第 414 行|
|宿敌榜|TabButton|第 415 行|
|关系动态|TabButton|第 416 行|
|主将|DataGridTextColumn|第 439 行|
|主将势力|DataGridTextColumn|第 440 行|
|对方|DataGridTextColumn|第 441 行|
|对方势力|DataGridTextColumn|第 442 行|
|详情|DataGridTextColumn|第 443 行|
|状态|DataGridTextColumn|第 444 行|
|时间|DataGridTextColumn|第 445 行|
|刷新|KarmaButton|第 453 行|
|收起查询|KarmaButton|第 454 行|
|锁定 / 解锁|KarmaButton|第 459 行|

## src/Modules/Live/Rules/KarmaSettings.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|被击破|TextBox · 恩怨|第 26 行|
|被助攻|TextBox · 恩怨|第 27 行|
|第二败额外|TextBox · 恩怨|第 28 行|
|第三败起额外|TextBox · 恩怨|第 29 行|
|单挑落败|TextBox · 交锋|第 30 行|
|被俘|TextBox · 交锋|第 31 行|
|再输单挑|TextBox · 交锋|第 32 行|
|再遭抓捕|TextBox · 交锋|第 33 行|
|再次被助攻|TextBox · 交锋|第 34 行|
|围攻击破|TextBox · 交锋|第 35 行|
|首次互败|TextBox · 交锋|第 36 行|
|复仇失败|TextBox · 交锋|第 37 行|
|搭档反目|TextBox · 交锋|第 38 行|
|亲友单挑落败|TextBox · 牵连|第 39 行|
|亲友被俘|TextBox · 牵连|第 40 行|
|亲友被杀|TextBox · 牵连|第 41 行|
|战友被杀|TextBox · 牵连|第 42 行|
|失城|TextBox · 牵连|第 43 行|
|灭国|TextBox · 牵连|第 44 行|
|部下自立|TextBox · 牵连|第 45 行|
|自立为帝|TextBox · 牵连|第 46 行|
|投奔后记仇|TextBox · 牵连|第 47 行|
|产生厌恶|TextBox · 恩怨|第 49 行|
|解除厌恶|TextBox · 恩怨|第 55 行|
|击破减仇|TextBox · 复仇|第 56 行|
|助攻减仇|TextBox · 复仇|第 57 行|
|好友代偿|TextBox · 复仇|第 58 行|
|好友连带|TextBox · 复仇|第 59 行|
|参战连带|TextBox · 复仇|第 60 行|
|战友连带|TextBox · 复仇|第 61 行|
|代友复仇|TextBox · 情义|第 62 行|
|连续配合|TextBox · 同袍|第 63 行|
|久别再战|TextBox · 同袍|第 64 行|
|助友雪耻|TextBox · 同袍|第 65 行|
|同袍共患难|TextBox · 同袍|第 66 行|
|单挑代友|TextBox · 同袍|第 67 行|
|抓捕代友|TextBox · 同袍|第 68 行|
|同旬再战|TextBox · 协力|第 69 行|
|第五次配合|TextBox · 协力|第 70 行|
|击破敌君|TextBox · 协力|第 71 行|
|同仇敌忾|TextBox · 协力|第 72 行|
|昔日敌手|TextBox · 协力|第 73 行|
|攻城论功|TextBox · 君臣|第 74 行|
|灭国论功|TextBox · 君臣|第 75 行|
|在野入仕|TextBox · 君臣|第 76 行|
|升任太守|TextBox · 君臣|第 77 行|
|直接配合|TextBox · 情义|第 78 行|
|同为助攻|TextBox · 情义|第 79 行|
|首次互助|TextBox · 情义|第 80 行|
|复仇配合额外|TextBox · 情义|第 81 行|
|产生亲爱|TextBox · 情义|第 83 行|
|解除亲爱|TextBox · 情义|第 89 行|
|直接配合减仇|TextBox · 反转|第 90 行|
|同为助攻减仇|TextBox · 反转|第 91 行|
|击破旧友减情义|TextBox · 反转|第 92 行|
|助攻旧友减情义|TextBox · 反转|第 93 行|
|亲爱动态上限|TextBox · 名单|第 94 行|
|厌恶动态上限|TextBox · 名单|第 95 行|
|亲爱领先值|TextBox · 名单|第 96 行|
|厌恶领先值|TextBox · 名单|第 97 行|
|亲爱建立保护月|TextBox · 名单|第 98 行|
|厌恶建立保护月|TextBox · 名单|第 99 行|
|亲爱近期保护月|TextBox · 名单|第 100 行|
|厌恶近期保护月|TextBox · 名单|第 101 行|
|第 7–12 月|TextBox · 消退|第 102 行|
|第 13–24 月|TextBox · 消退|第 103 行|
|第 25 月起|TextBox · 消退|第 104 行|

## src/Presentation/Settings/PolicyCapacityDialog.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|施政格子数量|Title|第 19 行|
|载入我的默认|Button|第 41 行|
|保存为我的默认|Button|第 42 行|
|恢复内置|Button|第 47 行|
|保存配置|Button|第 48 行|
|取消|Button|第 54 行|

## src/Presentation/Settings/PolicyWeightsWindow.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|恢复默认|Content|第 34 行|
|确定|Content|第 35 行|
|取消|Content|第 36 行|
|施政效果权重（0–100）|Title|第 70 行|

## src/Presentation/Settings/FakeNewsCurveWindow.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|伪报成功率曲线|Title|第 23 行|
|基础成功率，1～100%|ToolTip|第 34 行|
|恢复默认|Button|第 54 行|
|取消|Button|第 59 行|
|使用此曲线|Button|第 60 行|

## src/Presentation/Shell/UpdatePrompt.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
