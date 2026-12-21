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
  "device_code": "2号堆垛机",
  "fault_description": "设备检测到安全门未关闭，安全联锁条件不满足，导致堆垛机停止运行。",
  "root_cause": "安全门未关闭或安全门检测回路异常，安全联锁条件不满足导致设备停止运行。",
  "risk_level": "HIGH",
  "suggestions": [
    "确认设备周边人员安全及安全门实际状态。",
    "检查安全门传感器及PLC输入状态。",
    "由专业人员检查安全继电器及安全回路。"
  ]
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
  "device_code": "3号堆垛机",
  "fault_description": "设备发生未知报警并处于故障停机状态。当前缺少报警代码定义，无法确定具体故障现象。",
  "root_cause": "报警代码 E999 未定义，现有信息不足以确定根本原因，需结合PLC及变频器故障记录进一步定位。",
  "risk_level": "HIGH",
  "suggestions": [
    "获取设备厂家报警手册，确认E999定义。",
    "读取PLC及变频器故障记录，定位控制系统及驱动系统异常。",
    "分析故障发生前设备动作和WCS任务记录，判断故障是否与运行任务有关。"
  ]
}
