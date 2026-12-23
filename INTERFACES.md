# 模块接口草案

本文定义语义，具体语言、类型名称和异步实现待源码接入后确定。

## 统一监视记录 Telegram

| 字段 | 约定 |
| --- | --- |
| seq / timestamp | 会话内单调递增序号、带时区的毫秒时间。排序以序号为准 |
| interfaceId / transport | 连接实例标识，以及 tunnel、routing、usb、mqtt 或 replay |
| direction / operation | rx、tx 或 confirm，以及 read、write、response 或 unknown |
| source / destination | 源物理地址、目标地址。无法获取时留空 |
| raw / payload | 可获得的原始帧、应用数据，展示为十六进制。缺失时留空 |
| dpt / value / error | 可空类型编号、工程值和错误原因。读取请求不填值，区分空值与数字 0 |

## 调用约定

- Transport.open(config) 与 close() 返回连接状态或错误。重复关闭应安全。通过 onReceive(frame) 上报原始输入。
- Transport.send(request) 显式指定接口、目标、操作和数据，返回请求标识和本地发送结果。总线确认与设备反馈分别记录。
- Codec.decode(frame, mapping) 返回解析字段与错误。encode(command) 校验地址、类型和值，失败时不发送。
- Monitor.append(record) 写入有界缓存。snapshot(filter) 按序号返回记录。暂停仅冻结当前视图，clear() 清空共享缓存并通知各视图，序号继续递增。
- Simulator.handle(record) 返回待发送的反馈计划，包含目标接口、反馈地址、值和延时。调度器负责执行，离线回放默认禁用真实发送。

## 离线样例

为 13/0/1 配置 DPT 1.001，输入一次写入值 1。监视器应显示“开”。启用模拟反馈并配置 13/1/1 后，应产生一条延时 50 ms 的计划。将输入改成发送确认，应产生零条计划。示例地址仅供测试。
