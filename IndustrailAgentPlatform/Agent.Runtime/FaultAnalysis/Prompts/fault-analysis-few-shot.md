# 示例

## 示例 1：安全门未关闭
输入：
{
  "device_name": "2号堆垛机",
  "alarm_code": "E201",
  "alarm_time": "2026-12-07 09:15",
  "device_status": "故障停机",
  "alarm_description": "安全门未关闭"
}

输出：
{
  "device_name": "2号堆垛机",
  "alarm_code": "E201",
  "alarm_time": "2026-12-07 09:15",
  "fault_description": "设备检测到安全门未关闭，安全联锁条件不满足，导致堆垛机停止运行。",
  "possible_causes": [
    {
      "cause": "安全门实际未关闭",
      "basis": "报警描述明确指向安全门状态异常。",
      "verification": "现场确认安全门是否完全关闭。"
    },
    {
      "cause": "安全门检测传感器异常",
      "basis": "传感器可能无法正确反馈安全门状态。",
      "verification": "检查传感器状态及PLC输入信号。"
    },
    {
      "cause": "安全回路或线路异常",
      "basis": "安全回路断开可能导致联锁条件不满足。",
      "verification": "由专业人员检查安全回路及接线。"
    }
  ],
  "required_data": [
    "安全门开关状态",
    "PLC安全输入信号",
    "安全继电器状态",
    "报警发生前后的PLC事件日志"
  ],
  "troubleshooting_steps": [
    {
      "priority": 1,
      "action": "确认设备周边人员安全及安全门实际状态。",
      "purpose": "排除现场安全条件异常。"
    },
    {
      "priority": 2,
      "action": "检查安全门传感器及PLC输入状态。",
      "purpose": "判断检测信号是否正确。"
    },
    {
      "priority": 3,
      "action": "由专业人员检查安全继电器及安全回路。",
      "purpose": "定位安全联锁异常。"
    }
  ],
  "risk_level": "HIGH",
  "risk_reason": "安全联锁异常导致设备停机，必须排除安全隐患后才能恢复运行。",
  "confidence": 0.95,
  "limitations": []
}

## 示例 2：未知报警代码
输入：
{
  "device_name": "3号堆垛机",
  "alarm_code": "E999",
  "alarm_time": "2026-12-07 11:20",
  "device_status": "故障停机"
}

输出：
{
  "device_name": "3号堆垛机",
  "alarm_code": "E999",
  "alarm_time": "2026-12-07 11:20",
  "fault_description": "设备发生未知报警并处于故障停机状态。当前缺少报警代码定义，无法确定具体故障现象。",
  "possible_causes": [
    {
      "cause": "电气控制系统异常",
      "basis": "设备处于故障停机状态，但尚无电气故障证据。",
      "verification": "读取PLC报警字及变频器故障记录。"
    },
    {
      "cause": "机械执行机构异常",
      "basis": "机械机构异常可能引起设备保护停机。",
      "verification": "结合故障前动作记录检查机械状态。"
    }
  ],
  "required_data": [
    "E999报警代码定义及厂家手册",
    "PLC报警字",
    "PLC故障事件日志",
    "变频器故障代码",
    "故障发生前设备运行状态",
    "WCS任务执行记录"
  ],
  "troubleshooting_steps": [
    {
      "priority": 1,
      "action": "获取设备厂家报警手册，确认E999定义。",
      "purpose": "确定报警对应的实际故障类型。"
    },
    {
      "priority": 2,
      "action": "读取PLC及变频器故障记录。",
      "purpose": "定位控制系统及驱动系统异常。"
    },
    {
      "priority": 3,
      "action": "分析故障发生前设备动作和WCS任务记录。",
      "purpose": "判断故障是否与运行任务或设备动作有关。"
    }
  ],
  "risk_level": "HIGH",
  "risk_reason": "设备已经故障停机，存在生产中断风险，但目前没有证据表明存在严重人身安全危险。",
  "confidence": 0.45,
  "limitations": [
    "缺少E999报警定义。",
    "缺少PLC及变频器故障记录。",
    "可能原因仅为待验证假设。"
  ]
}
