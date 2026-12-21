## 概述

本目录遵循 [../AGENTS.md](../AGENTS.md)。Discussions 使用 MySQL，运行时映射见 [Zongsoft.Discussions.mapping](../src/Zongsoft.Discussions.mapping)。

## 职责边界

- [MySQL 脚本](Zongsoft.Discussions-mysql.sql) 定义论坛、消息和收件人表。部署时使用同一 MySQL 数据库及支持事务的 InnoDB 表。
- `Discussions_UserMessage` 通过 `MessageId` 关联 `Discussions_Message`，通过 `UserId` 关联 `Discussions_UserProfile`。三者须使用同一个数据源。
- `Zongsoft.Discussions.md` 记录数据库结构说明。行为和类型以映射及目标数据库脚本共同核对，发现不一致时明确指出。

## 高风险契约

- 保持表名、列名、复合主键、外键/关系、序列策略、空值、默认值和索引与 `.mapping` 及 `Models` 一致。
- `SiteId` 参与租户隔离和多组复合键；不得为了简化脚本移除其约束意义。
- 论坛、主题、帖子、附件、投票和最近活动字段存在跨表关系与冗余统计；更改列时检查对应服务的更新逻辑。
- `Message` 和 `UserMessage` 跟随模块连接，不对单个实体指定驱动。

## 验证

- 对照 MySQL 脚本、映射及模型检查字段和关联约束。验证发送消息时同时检查消息记录和收件人记录。
- 可执行验证必须使用一次性数据库，记录数据库产品与版本，并检查建库、约束和代表性查询。
- 未经明确授权，不在共享或生产数据库执行 DDL，不自动生成或应用破坏性迁移。
