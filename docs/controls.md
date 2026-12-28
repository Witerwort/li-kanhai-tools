# 控件、选项与事件索引

配合 [功能手册](features.md) 使用。这里列出静态 XAML 控件、地图网页控件、运行时表单中可识别的标签及数据表注册项。内部名称用于定位源文件。隐藏项和条件项仅在对应状态出现。自动索引不能证明所有操作均已实机通过。
本次识别 1150 项，包含重复页面中的同名操作和选项。


## src/Presentation/Commentary/CommentaryPage.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|UserControl|—|—|
|Button 启动 AI 解说|ToggleCommentaryButton|Click → ToggleCommentary_Click|
|ComboBox|TextModelCombo|SelectionChanged → SettingControl_Changed|
|ComboBox|VoiceModelCombo|SelectionChanged → SettingControl_Changed|
|Button 刷新 F13 模型列表|RefreshModelsButton|Click → RefreshModels_Click|
|Slider|VolumeSlider|ValueChanged → VolumeSlider_ValueChanged，Minimum 0，Maximum 100|
|CheckBox 播报时同步显示工具内文字|SyncSubtitleCheck|Checked → SettingControl_Changed，Unchecked → SettingControl_Changed|
|Button 暂停播报|PauseResumeButton|Click → PauseResume_Click|
|Button 跳过当前|SkipButton|Click → Skip_Click|
|Button 清空队列|ClearQueueButton|Click → ClearQueue_Click|
|Button 手动试听一句|PreviewSampleButton|Click → PreviewSample_Click|
|Button 取消试听|CancelPreviewButton|Click → CancelPreview_Click|
|ComboBox|StyleCombo|SelectionChanged → StyleCombo_Changed|
|TextBox|CustomPromptBox|TextChanged → SettingControl_Changed，MaxLength 500|
|TextBox|MinCooldownBox|TextChanged → SettingControl_Changed，MaxLength 4|
|TextBox|IdleWarmupBox|TextChanged → SettingControl_Changed，MaxLength 4|
|Button 保存解说设置|SaveSettingsButton|Click → SaveSettings_Click|
|Button 重新读取设置|ReloadSettingsButton|Click → ReloadSettings_Click|
|Button 清空日志|ClearLogButton|Click → ClearLog_Click|
|ListBox|LogList|—|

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
|Button 打开地图|OpenMapButton|Click → Open3D_Click|
|Button 切换目录|—|Click → Open_Click|
|Button 方案切换|OpenProfilesButton|Click → OpenProfiles_Click|
|Button 独立窗口编辑|OpenIndependentButton|Click → OpenIndependent_Click|
|Button 使用说明|MapHelpButton|Click → OpenHelp_Click|

## src/Presentation/ModelConnections/ModelConnectionsPage.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|UserControl|—|—|
|Button 文本模型|TextModeButton|Click → TextMode_Click|
|Button 语音模型|VoiceModeButton|Click → VoiceMode_Click|
|Button 新增|NewButton|Click → New_Click|
|Button 重新读取|ReloadButton|Click → Reload_Click|
|ListBox 接入配置列表|ProfileList|SelectionChanged → Profile_Changed|
|Button 保存配置|SaveButton|Click → Save_Click|
|Button 设为默认|DefaultButton|Click → Default_Click|
|Button 删除配置|DeleteButton|Click → Delete_Click|
|TextBox 配置名称|NameBox|TextChanged → Field_Changed，MaxLength 80|
|ComboBox 服务商|ProviderBox|SelectionChanged → Provider_Changed|
|ComboBox 语音服务商|VoiceProviderBox|SelectionChanged → VoiceProvider_Changed|
|TextBox API 基础地址|BaseUrlBox|TextChanged → Endpoint_Changed，MaxLength 2048，IsReadOnly True|
|PasswordBox API 密钥|KeyBox|PasswordChanged → Key_Changed，MaxLength 4096|
|CheckBox 保存时清除已存密钥|ClearKeyBox|Checked → ClearKey_Changed，Unchecked → ClearKey_Changed|
|ComboBox 模型 ID|ModelBox|TextBoxBase.TextChanged → Field_Changed，SelectionChanged → Field_Changed|
|Button 获取语音模型|FetchVoiceModelsButton|Click → FetchVoiceModels_Click|
|TextBox 音色 ID|VoiceIdBox|TextChanged → Field_Changed，MaxLength 128|
|Button 上传录音克隆音色|CloneVoiceButton|Click → CloneVoice_Click|
|Button 取消克隆|CancelCloneButton|Click → CancelClone_Click|
|TextBox 默认语速|VoiceSpeedBox|TextChanged → Field_Changed，MaxLength 8|
|ComboBox 音频格式|VoiceFormatBox|SelectionChanged → Field_Changed|
|Button 试听测试|PreviewVoiceButton|Click → PreviewVoice_Click|
|Button 取消试听|CancelPreviewButton|Click → CancelTest_Click|
|Button 检测连接并获取模型|TestButton|Click → Test_Click|
|Button 取消检测|CancelTestButton|Click → CancelTest_Click|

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
|TabItem 逃脱规则|EscapeTab|—|
|TextBox|StarScoreBox|—|
|TextBox|QuotaPercentBox|—|
|TextBox|LeaderMinPercentBox|—|
|TextBox|LeaderMaxPercentBox|—|
|TextBox|OrdinaryEscapePercentBox|—|
|TextBox|EscapeInfluencePercentBox|—|
|TextBox|EscapeUnder85Box|—|
|TextBox|EscapeUnder90Box|—|
|TextBox|EscapeUnder95Box|—|
|TextBox|EscapeUnder100Box|—|
|TextBox|EscapeAtLeast100Box|—|
|TabItem 投奔选城|DestinationTab|—|
|TextBox|MaxHopsBox|—|
|TextBox|FrontierWeightBox|—|
|CheckBox 同势力边城调任|FrontierTransferBox|—|
|CheckBox 旧臣战场选将优先|FrontierCombatBox|—|
|TextBox|WeightRulerBox|—|
|TextBox|WeightArrivedBox|—|
|TextBox|WeightStrongBox|—|
|TextBox|WeightWeakBox|—|
|TabItem 亲友相随|CompanionsTab|—|
|TextBox|DeputyMinBox|—|
|TextBox|DeputyMaxBox|—|
|TextBox|OrdinaryMinBox|—|
|TextBox|OrdinaryMaxBox|—|
|TextBox|FollowSpouseOrOathBox|—|
|TextBox|FollowFamilyBox|—|
|TextBox|FollowMutualBox|—|
|TextBox|FollowOneWayBox|—|
|TabItem 残部兵力|TroopsTab|—|
|TextBox|SoldiersBox|—|
|TextBox|WoundedBox|—|
|TextBox|TroopsUnder70Box|—|
|TextBox|TroopsUnder80Box|—|
|TextBox|TroopsUnder90Box|—|
|TextBox|TroopsUnder100Box|—|
|TextBox|TroopsUnder110Box|—|
|TextBox|TroopsAtLeast110Box|—|
|TabItem 故国复仇|RevengeTab|—|

## src/Presentation/Settings/AlliancePlayWindow.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|Window 败军归途 · 分配示例|—|—|

## src/Presentation/Shell/MainWindow.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|FluentWindow 🌰看海工具|—|—|
|Button|ThemeToggleButton|Click → ThemeToggle_Click，ToolTip 点击在 跟随系统 / 墨夜深色 / 暖昼宣纸 间切换|
|Button 检查更新|CheckUpdateButton|Click → CheckUpdates_Click|
|Button 一键更新|InstallUpdateButton|Click → InstallUpdate_Click|
|Button|GameNav|Click → GameNav_Click|
|Button|RecordNav|Click → RecordNav_Click|
|Button|LiveOfficerNav|Click → LiveOfficerNav_Click|
|Button|Helper106Nav|Click → Helper106Nav_Click|
|Button|BiliNav|Click → BiliNav_Click|
|Button|RegionIncomeNav|Click → RegionIncomeNav_Click|
|Button|TacticNav|Click → TacticNav_Click|
|Button|FormationNav|Click → FormationNav_Click|
|Button|MapTerrainNav|Click → MapTerrainNav_Click|
|Button|PersonalityNav|Click → PersonalityNav_Click|
|Button|OfficerNav|Click → OfficerNav_Click|
|Button|EntertainmentNav|Click → EntertainmentNav_Click|
|Button|ModelConnectionsNav|Click → ModelConnectionsNav_Click|
|Button|CommentaryNav|Click → CommentaryNav_Click|
|Button 保存并应用|—|Click → Save_Click|
|Button 刷新状态|RefreshStateButton|Click → Refresh_Click|
|Button 启动游戏|—|Click → StartGame_Click|
|Button 打开战绩监控|—|Click → RecordNav_Click|
|TextBox|ExeBox|IsReadOnly True|
|Button 选择 EXE|—|Click → ChooseExe_Click|
|ToggleSwitch|BattlefieldSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|GateGarrisonSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|AllianceSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|Button 高级…|AllianceAdvancedButton|Click → AllianceAdvanced_Click，ToolTip 调整评分、距离、人数比例和士兵、伤兵|
|Button 示例…|AlliancePlayButton|Click → AlliancePlay_Click，ToolTip 按当前设置查看分配示例，不改变游戏。|
|Button 诊断|AllianceDiagnosticsButton|Click → AllianceDiagnostics_Click，ToolTip 游戏退出前读取两阶段结算诊断，打开已归档的中文日志。|
|ToggleSwitch|LegionSwitch|Checked → LegionSwitch_Changed，Unchecked → LegionSwitch_Changed|
|ToggleSwitch|FakeNewsSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|Button 曲线…|—|Click → FakeNewsCurve_Click|
|ToggleSwitch|DamageRepairSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|YangpingSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|PolicySwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|Button 格子…|—|Click → PolicyCapacity_Click|
|Button 权重…|—|Click → PolicyWeights_Click|
|ToggleSwitch|MufuSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|TradePrioritySwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|HeartSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|CustomSuccessionSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|AdjacencySwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|GateSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|HookSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|SpeedFourSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|TooltipSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|CustomTraits28Switch|Checked → Switch_Changed，Unchecked → Switch_Changed|
|ToggleSwitch|ObserverSaveSwitch|Checked → Switch_Changed，Unchecked → Switch_Changed|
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

## src/Presentation/Theme/DarkTheme.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|

## src/Presentation/Theme/LightTheme.xaml

|控件或字段|标识或取值|事件或说明|
|---|---|---|

## F07 · map-3d-editor/static/index.html

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|☰ button|treeToggle|aria-label=切换地图树|
|查看 button|inspect|title=查看（1）|
|地形 button|terrain|title=地形（2）|
|高度 button|raise|title=高度（3）|
|府域 button|area|title=府域（4）|
|据点 button|site|title=据点（5）|
|input search|mapSearch|aria-label=搜索据点或坐标 placeholder=搜索据点 / 坐标　Ctrl+K|
|↶ button|historyUndo|aria-label=撤销 title=撤销（Ctrl+Z） disabled=None|
|↷ button|historyRedo|aria-label=重做 title=重做（Ctrl+Y） disabled=None|
|俯视 button|topView|—|
|近景 button|detailView|—|
|全图 button|overview|—|
|input search|treeFilter|aria-label=筛选地图树 placeholder=筛选名称 / 编号|
|select|treeScope|—|
|全部据点 option|all|value=all|
|只看有问题 option|issues|value=issues|
|只看已修改 option|changed|value=changed|
|确认应用 button|previewApply|—|
|取消 button|previewCancel|—|
|工具 button|tools|—|
|检查 button|checks|—|
|工程与方案 button|profiles|—|
|范围显示 select|territoryMode|—|
|府域范围 option|1|value=1|
|都市圈范围 option|2|value=2|
|关闭范围 option|0|value=0|
|府域与都市圈着色 input checkbox|territoryFill|—|
|当前府域所属都市 select|regionCity|—|
|暂存都市圈 button|applyRegionCity|—|
|恢复原归属 button|restoreRegionCity|—|
|笔刷工具 select|brushTool|—|
|input number|fillLimit|min=1 max=48400 value=1500|
|水陆高度联动 input checkbox|linkWater|checked=None|
|目标地形 select|terrain|—|
|原版地表材质 select|nativeMaterial|—|
|所属府域 select|area|—|
|input checkbox|boxAreas|—|
|格子半径  input range|tileRadius|min=0 max=8 value=0|
|多选格子后统一修改 input checkbox|batchMode|—|
|应用（0 格） button|applyBatch|disabled=None|
|清空选区 button|clearBatch|—|
|高度笔刷半径  input range|heightRadius|min=3 max=150 value=25|
|高度笔刷强度 input number|heightAmount|min=0 max=500 value=30|
|参考高度 select|flattenMode|—|
|落笔首格 option|start|value=start|
|锁定高度 option|fixed|value=fixed|
|锁定高度（Alt 取样） input number|targetHeight|min=0 max=65535 value=300|
|撤销 button|undoStrokeBtn|—|
|当前据点 select|siteChoice|—|
|定位 button|locateSite|—|
|移动到选格 button|moveSite|—|
|新名称  input|renameSiteValue|—|
|应用改名 button|renameSite|—|
|编辑关墙格 button|wallTool|—|
|点选城市对 button|pairTool|—|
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
|初始耐久 input number|initialDurability|min=1 max=65535 value=3000|
|input number|initialGold|min=0 max=65535 placeholder=沿用原府|
|input number|initialFood|min=0 max=65535 placeholder=沿用原府|
|input number|initialTroops|min=0 max=65535 placeholder=沿用原府|
|在选格新增 button|addSite|—|
|当前都市的连接目标 select|sitePair|—|
|建立城市对 button|linkSite|—|
|移除城市对 button|unlinkSite|—|
|撤销 button|undoSite|—|
|重做 button|redoSite|—|
|重新检查 button|refreshChecks|—|
|重新读取当前地图并自动配准 button|autoAlignCurrent|—|
|名称 input|exportName|placeholder=输入工程、方案或导出名称|
|保存工程 button|saveDraft|—|
|另存为 button|saveDraftAs|—|
|打开工程 select|draftList|—|
|打开所选工程 button|loadDraft|—|
|恢复原始地图到画布 button|resetMap|—|
|input number|scenarioNumber|value=1|
|保存为地图方案 button|saveProfile|—|
|已存方案 select|profileList|—|
|启用到游戏 button|activateProfile|—|
|恢复原版 button|restoreProfile|—|
|导出选中方案 button|exportProfile|—|
|清理改动区植被 input checkbox|clearPlants|checked=None|
|清理改动区山石 input checkbox|clearRocks|checked=None|
|清理旧道路贴花 input checkbox|clearDecals|—|
|导出独立测试包 button|exportBtn|—|
|导出地图设计 button|exportDesign|—|
|保存原始地图副本 button|exportOriginal|—|
|保存到游戏目录 button|saveGame|—|
|包含修改记录.json 的目录 input text|recoveryFolder|—|
|核对并继续覆盖 button|resumeGameSave|—|
|城市对连线 input checkbox|cityLines|—|
|府相邻连线 input checkbox|regionLines|—|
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
|▸ 日志 button|logToggle|—|
|只看错误 input checkbox|errorsOnly|—|
|复制日志 button|copyLog|—|
|取消 button|cancel|value=cancel|
|确认 button|decisionApply|value=apply|

## F07 · 地图帮助窗口

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|使用说明|IndependentMapHelpButton|在独立编辑窗打开离线图解手册。|
|在浏览器打开|MapManualOpenBrowserButton|用系统浏览器打开同一份离线手册。|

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
|浏览…|Content|第 82 行|
|管理 ▾|Content|第 106 行|
|运行审计|Header|第 109 行|
|修复战绩…|Header|第 110 行|
|删除整局…|Header|第 111 行|
|精简本局并回收空间…|Header|第 112 行|
|管理数据库备份|Header|第 113 行|
|正在读取…|Header|第 114 行|
|七页查询|Header|第 199 行|
|战绩表|Header|第 210 行|
|采集设置|Header|第 243 行|
|↻ 刷新诊断|Content|第 310 行|
|状态与日志|Header|第 320 行|

## src/Presentation/Records/NativeRecordPreview.Table.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|删除选中记录…|Content|第 63 行|
|切换综合战绩和击破排行，按列名排序|ToolTip|第 108 行|
|每页行数，点击列名排序|ToolTip|第 140 行|
|上一页|AddPageButton|第 155 行|
|下一页|AddPageButton|第 156 行|
|＋ 添加条件|Content|第 365 行|
|重置|Content|第 392 行|

## src/Presentation/Bili/NativeBiliPreview.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|连接直播间|Content|第 70 行|
|断开|Content|第 71 行|
|重试扫码连接|Content|第 72 行|
|打开悬浮字幕|Content|第 74 行|
|弹幕与字幕设置|Content|第 75 行|
|隐藏抖音网页|DanmakuDouyinRoom|第 208 行|
|显示抖音网页|DanmakuDouyinRoom|第 208 行|
|关闭悬浮字幕|Content|第 392 行|

## src/Presentation/Bili/NativeBiliPreview.Layout.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|查看命令格式|ToolTip|第 294 行|
|刷新弹幕页|ToolTip|第 300 行|
|B站（扫码登录）|直播平台 · ComboBox|第 310 行|
|抖音|直播平台 · ComboBox|第 310 行|
|扫码并连接|DanmakuConnect|第 321 行|
|刷新|Content|第 367 行|
|弹幕消息|Header|第 418 行|
|清空|Content|第 451 行|
|导出 CSV|Content|第 456 行|
|输入弹幕指令测试（如 查询关系网：赵云、查询战绩：吕布）|ToolTip|第 468 行|
|试查指令|Content|第 473 行|
|接收时间|Header|第 506 行|
|观众|Header|第 510 行|
|弹幕内容|Header|第 514 行|
|指令与冷却|Header|第 521 行|
|查看城市冷却|Content|第 537 行|
|调整数量与冷却|Content|第 542 行|
|分别调整加兵、加钱、加粮的数量和冷却秒数|ToolTip|第 544 行|
|重置全部冷却|Content|第 549 行|
|悬浮字幕|Header|第 569 行|
|打开完整字幕与规则设置|Content|第 590 行|
|运行日志|Header|第 601 行|
|重新自检|Content|第 622 行|
|日志目录|Content|第 627 行|
|清空日志|Content|第 632 行|

## src/Presentation/Bili/NativeBiliPreview.Points.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|启用积分|Content|第 33 行|
|高级选项|Header|第 37 行|
|启用礼物积分|Content|第 40 行|
|按价值|礼物计分方式 · ComboBox|第 42 行|
|按件|礼物计分方式 · ComboBox|第 42 行|
|水友积分|Header|第 62 行|
|保存规则|Button|第 171 行|
|查询免费 · 分值可自填，填 0 免扣或停发|Label|第 172 行|
|资源扣分|Label|第 176 行|
|加兵扣分|ComboBox|第 177 行|
|加钱扣分|ComboBox|第 178 行|
|加粮扣分|ComboBox|第 179 行|
|杀敌奖励|Label|第 180 行|
|每杀敌（兵）|ComboBox|第 181 行|
|奖励积分|ComboBox|第 182 行|
|每阵斩 1 将加|ComboBox|第 183 行|
|请在战绩监控开启抓捕探针（含单挑），确认运行后在弹幕设置选择同一战绩库和局名。阵斩等待 15 秒以上复核。|ToolTip|第 184 行|
|所选账号礼物余值|TextBlock|第 191 行|
|关闭后停止礼物加分，保留原兑换规则和余值。修改后请点顶部「保存规则」。|Label|第 194 行|
|礼物兑换|Label|第 197 行|
|抖币数量|ComboBox|第 210 行|
|抖音礼物加分|ComboBox|第 211 行|
|电池数量|ComboBox|第 212 行|
|B站礼物加分|ComboBox|第 213 行|
|每件礼物加分|ComboBox|第 214 行|
|刷新名单|Button|第 227 行|
|右键水友可管理积分、武将和关联账号|Label|第 228 行|
|选中名单中的水友后，也可以按 Shift+F10。主副账号共用积分和杀敌进度，发送「我的积分」可查余额。|ToolTip|第 231 行|
|清除全部积分|Button|第 233 行|
|黑名单|Content|第 235 行|
|平台 · 水友（账号）|水友积分名单列|第 246 行|
|可用积分|水友积分名单列|第 247 行|
|绑定武将 · 杀敌进度|水友积分名单列|第 247 行|
|待识别（最近 50 条发言）|Header|第 260 行|
|收起|Content|第 267 行|
|当前操作水友|TextBlock|第 282 行|
|清除该水友积分|名单右键 · MenuItem|第 374 行|
|清零该水友的可用积分，关联账号的共用余额也会清零。|ToolTip|第 374 行|
|删除用户|名单右键 · MenuItem|第 376 行|
|删除名单中的这个平台账号，保留其历史流水。|ToolTip|第 376 行|
|加入黑名单|名单右键 · MenuItem|第 378 行|
|删除此平台账号，并停止该账号的积分登记。|ToolTip|第 378 行|
|调整积分|名单右键 · MenuItem|第 382 行|
|输入正整数和可选备注。确认后加分或减分，余额不能为负。|ToolTip|第 382 行|
|绑定武将|名单右键 · MenuItem|第 383 行|
|读取自建武将档可提前长期绑定。读取本局武将可绑定战绩局内的武将。|ToolTip|第 383 行|
|跨平台关联|名单右键 · MenuItem|第 384 行|
|选择另一平台的账号。关联后共用积分和武将，解除时可分配副账号的积分。|ToolTip|第 384 行|
|关联账号|Button|第 393 行|
|解除时副账号分得|Label|第 394 行|
|解除关联|Button|第 396 行|
|分值|Label|第 402 行|
|备注|Label|第 404 行|
|加分|Button|第 406 行|
|减分|Button|第 407 行|
|读取武将|Button|第 423 行|
|读取已配置游戏账号的 editdataexSC.s14。|ToolTip|第 424 行|
|选择自建档|Button|第 425 行|
|读取本局武将|Button|第 426 行|
|选择自建武将文件|Title|第 435 行|
|绑定|Button|第 460 行|
|长期绑定|Button|第 461 行|
|自建武将按编号和姓名核对战绩，确认后才累计奖励。刷新名单可查看上次核对状态。|ToolTip|第 462 行|
|解绑|Button|第 463 行|
|自建档武将可提前长期绑定。按局绑定请从「读取本局武将」选择。|ToolTip|第 464 行|
|积分流水   ·   所选水友最近 100 笔，预留优先|Label|第 490 行|
|积分黑名单|Title|第 644 行|
|移出黑名单|Content|第 656 行|
|关闭|Content|第 657 行|

## src/Presentation/Bili/NativeBiliPreview.Quiz.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|授权模型读取所选剧本的候选武将姓名与五维条件|Content|第 29 行|
|开始问答|Content|第 44 行|
|停止问答|Content|第 45 行|
|手动下一题|Content|第 46 行|
|跳过本题|Content|第 47 行|
|重试奖励|Content|第 48 行|
|重试出题|Content|第 49 行|
|暂停自动出题|Content|第 50 行|
|提前提示|Content|第 51 行|
|立即揭晓|Content|第 52 行|
|停用本题|Content|第 53 行|
|曲海问答|Header|第 109 行|
|曲海版本|ComboBox|第 144 行|
|题目难度|ComboBox|第 145 行|
|开题间隔（分钟）|ComboBox|第 146 行|
|模型|ComboBox|第 147 行|
|本地剧本与模型授权|Header|第 160 行|
|选择本地剧本|Content|第 163 行|
|清除剧本|Content|第 164 行|
|指定城市转盘常开，独立于问答启停。发「转盘 成都」，中奖后按已设数量加兵或加粮，遵守城市冷却。|TextBlock|第 188 行|
|仅主播查看答案与出处|Header|第 273 行|
|最新模型回答（脱敏）|Header|第 276 行|
|模型出题调试日志|Header|第 277 行|
|选择武将剧本（只读）|Title|第 338 行|

## src/Presentation/Bili/NativeBiliSettingsWindow.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|常用预设：30 / 10 / 20 秒|Content|第 105 行|
|启用城市冷却|Content|第 113 行|
|数量 1–100000，冷却 0–86400 整秒。填 0 清除该项计时，关闭总开关并保存会清除全部计时。|Hint|第 117 行|
|竖条背景颜色|BiliOverlayVerticalBackgroundColor · TextBox|第 141 行|
|竖条背景不透明度|BiliOverlayVerticalBackgroundOpacity · Slider|第 149 行|
|0% 透明，100% 实色；文字始终清晰。拖动竖条中间分隔条可调比例，拖动右下角可调尺寸。|Hint|第 159 行|
|分两栏显示|Content|第 176 行|
|颜色使用 #RRGGBB 格式；大小与间距保存后在下次打开字幕时生效。|Hint|第 182 行|
|弹幕功能设置|Title|第 187 行|
|取消|Content|第 220 行|
|保存设置|Content|第 224 行|
|浏览…|Content|第 259 行|
|选择战绩数据库|Title|第 265 行|
|选择…|Content|第 396 行|

## src/Presentation/Bili/BiliWebLiveWindow.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|返回指定直播间|Content|第 25 行|
|B站官方扫码登录|Title|第 56 行|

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
|还原表单|CreateButton|第 40 行|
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
|1–5 对应 -20、-10、0、+10、+20|ToolTip|第 400 行|
|保存固定内心|Content|第 416 行|
|进入游戏后由固定内心功能读取|ToolTip|第 417 行|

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
|清除全部固定内心|CreateButton|第 91 行|
|清除当前账号自建武将档中的固定内心。|ToolTip|第 92 行|
|按名称或编号搜索|ToolTip|第 98 行|
|删除选中个性|CreateButton|第 110 行|
|撤销删除|CreateButton|第 111 行|
|删除选中武将|CreateButton|第 115 行|
|选择游戏根目录|CreateButton|第 149 行|
|选择剧本（编号、名称和文件名）|ToolTip|第 152 行|
|手动配置|Content|第 158 行|
|重新载入|CreateButton|第 176 行|
|保存到文件|CreateButton|第 240 行|
|还原改动|CreateButton|第 241 行|
|选择按武将名或头像资源编号命名的 PNG/JPG 图库|Title|第 293 行|
|在独立文件夹保存 V 大兼容副本|Title|第 344 行|
|选择包含 0010_SC 和 Profile 的曲海游戏根目录|Title|第 380 行|
|选择共享剧本|Title|第 389 行|
|选择武将所在剧本|Title|第 398 行|
|正在预读剧本名称…|ToolTip|第 472 行|
|选择游戏账号的 Saves 文件夹|Title|第 491 行|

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
|应用到当前战局|MakeButton|第 85 行|
|重新读取武将|MakeButton|第 86 行|
|安排登场／归属|MakeButton|第 93 行|
|刷新进程|CreateButton|第 122 行|
|读取战局|MakeButton|第 123 行|
|武将|CreateButton|第 124 行|
|战局数据表|CreateButton|第 125 行|
|按姓名、编号或城市搜索|ToolTip|第 150 行|
|载入／生成内心|CreateButton|第 380 行|

## src/Presentation/Live/EntertainmentPage.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|打开看海助手|Content|第 66 行|
|看海助手|Section|第 79 行|
|人物全随机|Section|第 80 行|
|人物关系|Section|第 82 行|
|因果与复仇|Section|第 83 行|
|编号|DataGridTextColumn|第 148 行|
|武将|DataGridTextColumn|第 149 行|
|所在位置|DataGridTextColumn|第 150 行|
|状态|DataGridTextColumn|第 151 行|
|被亲爱人数|DataGridTextColumn|第 152 行|
|被谁亲爱（完整名单）|DataGridTextColumn|第 153 行|
|被厌恶人数|DataGridTextColumn|第 154 行|
|被谁厌恶（完整名单）|DataGridTextColumn|第 155 行|
|随机补满亲爱和厌恶|Content|第 167 行|
|读取当前关系表|Content|第 168 行|

## src/Presentation/Settings/CityShuffleFeature.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|随机换城|CityShuffleToggle|游戏主程序 → 功能开关 → 地图与关隘。随机调整势力和武将所在的城市。退出游戏后保存并应用，按勾选部署或撤销。|

游戏大地图天平左侧的「换国」打开原生地图预览。在地图点击拟归属领地锁定整组，可见的已锁城市在城旗旁显示金锁。在野和未发现武将可独立分页和锁定。原生按钮提供空城、避原地、重抽、仅势力、仅武将、确认、应用和取消。

## src/Presentation/Live/EntertainmentPage.Random.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|下限|TextBox|第 52 行|
|上限|TextBox|第 53 行|
|浮动幅度|TextBox|第 54 行|
|浮动下限|TextBox|第 55 行|
|浮动上限|TextBox|第 56 行|
|高级|Content|第 139 行|
|历史武将|Choice|第 200 行|
|自建武将|Choice|第 201 行|
|排除|Header|第 312 行|
|编号|GridViewColumn|第 326 行|
|姓名|GridViewColumn|第 327 行|
|类别|GridViewColumn|第 328 行|
|状态|GridViewColumn|第 329 行|
|所在位置|GridViewColumn|第 330 行|
|排除武将|Content|第 400 行|
|重新读取|Content|第 401 行|
|清空排除|Content|第 402 行|
|按编号或姓名搜索排除名单|TextBox|第 422 行|
|原值浮动|ComboBox|第 443 行|
|全随机|ComboBox|第 443 行|
|能力|CheckBox|第 444 行|
|统率|CheckBox|第 448 行|
|武力|CheckBox|第 448 行|
|智力|CheckBox|第 448 行|
|政治|CheckBox|第 448 行|
|魅力|CheckBox|第 448 行|
|统率下限|TextBox|第 450 行|
|统率上限|TextBox|第 450 行|
|统率浮动幅度|TextBox|第 450 行|
|统率浮动下限|TextBox|第 450 行|
|统率浮动上限|TextBox|第 450 行|
|武力下限|TextBox|第 450 行|
|武力上限|TextBox|第 450 行|
|武力浮动幅度|TextBox|第 450 行|
|武力浮动下限|TextBox|第 450 行|
|武力浮动上限|TextBox|第 450 行|
|智力下限|TextBox|第 450 行|
|智力上限|TextBox|第 450 行|
|智力浮动幅度|TextBox|第 450 行|
|智力浮动下限|TextBox|第 450 行|
|智力浮动上限|TextBox|第 450 行|
|政治下限|TextBox|第 450 行|
|政治上限|TextBox|第 450 行|
|政治浮动幅度|TextBox|第 450 行|
|政治浮动下限|TextBox|第 450 行|
|政治浮动上限|TextBox|第 450 行|
|魅力下限|TextBox|第 450 行|
|魅力上限|TextBox|第 450 行|
|魅力浮动幅度|TextBox|第 450 行|
|魅力浮动下限|TextBox|第 450 行|
|魅力浮动上限|TextBox|第 450 行|
|政策与主义|CheckBox|第 478 行|
|个性|CheckBox|第 479 行|
|保持颜色|ComboBox|第 479 行|
|保持数量|ComboBox|第 479 行|
|自定数量|ComboBox|第 479 行|
|战法|CheckBox|第 480 行|
|阵型|CheckBox|第 481 行|
|内心|CheckBox|第 482 行|
|政策|Choice|第 483 行|
|主义|Choice|第 484 行|
|施政等级|Choice|第 485 行|
|物资偏好|Choice|第 492 行|
|九项倾向|Choice|第 493 行|
|开始随机|Content|第 574 行|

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
|暂停|KarmaButton|第 75 行|
|高级|KarmaButton|第 77 行|
|另立起点|KarmaButton|第 84 行|
|仇敌交战微调|Choice|第 352 行|
|分值预设|ComboBox|第 357 行|
|应用设置|KarmaButton|第 366 行|
|恢复推荐值|KarmaButton|第 367 行|
|还原|KarmaButton|第 374 行|
|原有关系|Choice|第 397 行|
|人物恩怨|TabButton|第 408 行|
|搭档榜|TabButton|第 409 行|
|宿敌榜|TabButton|第 410 行|
|关系动态|TabButton|第 411 行|
|主将|DataGridTextColumn|第 434 行|
|主将势力|DataGridTextColumn|第 435 行|
|对方|DataGridTextColumn|第 436 行|
|对方势力|DataGridTextColumn|第 437 行|
|详情|DataGridTextColumn|第 438 行|
|状态|DataGridTextColumn|第 439 行|
|时间|DataGridTextColumn|第 440 行|
|刷新|KarmaButton|第 448 行|
|收起查询|KarmaButton|第 449 行|
|锁定 / 解锁|KarmaButton|第 454 行|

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
|载入我的默认|Button|第 43 行|
|保存为我的默认|Button|第 44 行|
|恢复内置|Button|第 49 行|
|保存配置|Button|第 50 行|
|取消|Button|第 56 行|

## src/Presentation/Settings/PolicyWeightsWindow.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|恢复默认|Content|第 34 行|
|确定|Content|第 35 行|
|取消|Content|第 36 行|
|施政效果权重（0–100）|Title|第 74 行|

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

## src/Presentation/Live/EntertainmentPage.Rebirth.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|固定等待 / 随机区间|BattlefieldRebirthWaitMode|第 36 行|
|全部保留原值|Content|第 56 行|
|重抽项目与高级设置|Header|第 59 行|
|重抽项目与高级设置|BattlefieldRebirthRandomOptions|第 60 行|
|阵亡重生队列|BattlefieldRebirthQueue|第 68 行|
|启用阵亡重生|Content|第 77 行|
|暂停|Content|第 78 行|
|读取本局设置|Content|第 79 行|
|保存重生设置|Content|第 80 行|
|启用阵亡重生|BattlefieldRebirthEnable|第 82 行|
|暂停|BattlefieldRebirthPause|第 83 行|
|阵亡重生|Section|第 136 行|
|阵亡重生|BattlefieldRebirthSection|第 137 行|

## src/Presentation/Live/Helper106Window.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|看海助手 · 栗子看海工具|Title|第 31 行|
|看海与规则|Helper106Tab1|第 107 行|
|一键内心|Helper106Tab2|第 108 行|
|君主与模型|Helper106Tab3|第 109 行|
|实时看板 & OBS|Helper106Tab4|第 110 行|
|刷新全部规则|Button|第 182 行|
|关于看海助手|CardHeader|第 555 行|
|已完整集成 S14PK看海助手 V1.06 全部实时能力，并适配栗子看海工具暖昼宣纸 / 墨夜深色双主题|说明|第 555 行|
|• 功能参考 S14 看海助手 V1.06（2025-04-02，原作者 yxbv）。原助手说明列出的来源与致谢：一名one家、lang5239、zhaihouxi、阿尔傻斯、核武修改器、werrylee。|Label|第 556 行|
|• 适用范围：曲海 V2.7 与 V2.8 简中主程序（均为 1.0.8.0 基线）全部 9 项能力完整可用；写入前均做布局指纹校验与写后回读校验。|Label|第 558 行|
|• 实时看板与 OBS 浮窗：支持弹出独立极简浮窗（右键调宽、半透明、置顶），名将阈值与浮窗偏好自动保存至 features/helper106/settings.json。|Label|第 560 行|
|• 快捷键：武将列表使用 VAN 物理槽号；按 Ctrl+F 聚焦查找框，按 F3 定位下一条匹配武将。|Label|第 562 行|

## src/Presentation/Live/Helper106Window.Officers.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|仅君主|Content|第 51 行|
|全选当前表|Content|第 52 行|
|读取武将|Button|第 84 行|
|一键内心 · 武将范围与检索|CardHeader|第 85 行|
|按 VAN 物理槽号定位：1–1000 历史 · 1001–1100 古将 · 1101–1300 异族 · 1401–1550 自建|说明|第 85 行|
|槽号从|Label|第 95 行|
|到|Label|第 95 行|
|筛选|Button|第 96 行|
|查找|Label|第 105 行|
|下一项 (F3)|Button|第 106 行|
|全选默认 (3 档)|Button|第 116 行|
|全部保留|Button|第 121 行|
|应用所选武将|Button|第 127 行|
|批量设置目标内心|CardHeader|第 145 行|
|选择「保留」的项目不会修改；悬停项目可查看 AI 机制说明|说明|第 145 行|
|外国科技 ↗|Button|第 240 行|
|跳转至 F11 战局实时编辑查看外国与势力交易进度|ToolTip|第 246 行|
|重读势力与武将|Button|第 249 行|
|变更君主|CardHeader|第 257 行|
|安全替换指定势力君主，同步武将身份与军团都督|说明|第 257 行|
|目标势力 / 原君主|Label|第 266 行|
|继任新君主（限同军团）|Label|第 277 行|
|应用君主交接|Button|第 295 行|
|全选势力|Button|第 325 行|
|随机君主|CardHeader|第 326 行|
|为所选势力各抽选一名不同历史武将；支持先预览后写入|说明|第 326 行|
|原君主与军师|Label|第 328 行|
|抽选并预览君主|Button|第 335 行|
|应用预览结果|Button|第 354 行|
|读取武将|Button|第 388 行|
|武将 3D 模型|CardHeader|第 394 行|
|将任意武将战场建模替换为名将专属模型（0 恢复默认模型）|说明|第 394 行|
|查找武将|Label|第 396 行|
|下一项 (F3)|Button|第 397 行|
|目标 3D 模型|Label|第 398 行|
|应用模型|Button|第 399 行|

## src/Presentation/Live/Helper106Window.Observing.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|尚未开始统计|Label|第 27 行|
|预设|Label|第 83 行|
|全景看海|Button|第 84 行|
|显示部队|Button|第 85 行|
|原版默认|Button|第 86 行|
|新个性颜色|CreateFlatSwitchRow|第 145 行|
|刷新|Button|第 210 行|
|恢复|Button|第 211 行|
|应用|Button|第 212 行|
|视角上限|SetField|第 342 行|
|当前视角|SetField|第 343 行|
|地图滤镜一|SetField|第 344 行|
|地图滤镜二|SetField|第 345 行|
|死亡播报|SetField|第 346 行|
|征兵系数|SetField|第 347 行|
|武将规模|Header|第 474 行|
|开始实时统计|Button|第 488 行|
|停止|Button|第 490 行|
|清除|Button|第 492 行|
|名将阈值（统/武≥）|Label|第 508 行|
|弹出死亡 OBS 浮窗|Button|第 513 行|
|弹出势力 OBS 浮窗|Button|第 515 行|
|名将死亡统计|CardHeader|第 536 行|
|范围：VAN 槽号 1–1000 历史武将 · 阈值自动保存，暂停后重启自动重算|说明|第 536 行|
|势力情报 · 武将数 Top 10|CardHeader|第 569 行|
|实时统计在位势力的拥有武将数与城市规模（可独立弹出 OBS 柱状图浮窗）|说明|第 569 行|

## src/Native/Game/NativeGameReader.Helper106.Settings.cs

|控件或字段|标识或取值|事件或说明|
|---|---|---|
|战死|设置项|第 27 行|
|单挑|设置项|第 28 行|
|包围占领|设置项|第 29 行|
|显示敌部队情报|设置项|第 30 行|
|合并势力|设置项|第 31 行|
|敌势力的计略执行|设置项|第 32 行|
|敌势力的摒弃执行|设置项|第 33 行|
|能力上限突破|设置项|第 37 行|
|能力上限突破|new|第 37 行|
|新武将能力上限|设置项|第 38 行|
|新武将能力上限|new|第 38 行|
|武将个性上限（9 个）|设置项|第 39 行|
|武将个性上限（9 个）|new|第 39 行|
|编辑武将个性上限|设置项|第 42 行|
|编辑武将个性上限|new|第 42 行|
|新个性颜色|设置项|第 84 行|
|新个性颜色|new|第 84 行|
|视角上限|设置项|第 96 行|
|视角上限|new|第 96 行|
|当前视角|设置项|第 98 行|
|当前视角|new|第 98 行|
|地图滤镜一|设置项|第 99 行|
|地图滤镜一|new|第 99 行|
|地图滤镜二|设置项|第 100 行|
|地图滤镜二|new|第 100 行|
|死亡播报|设置项|第 101 行|
|死亡播报|new|第 101 行|
|征兵系数|设置项|第 102 行|
|征兵系数|new|第 102 行|
