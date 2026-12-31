using System;
using System.Collections.Generic;

namespace RouletteDeluxe
{
    public sealed class BallyCardPageDependencyRow
    {
        public string PageKey;
        public string TargetPages;
        public int[] CardCommands;
        public string[] UnresolvedRequirements;
    }

    // Runtime-shared starting dependency map from the plan's page table.
    // Only proven read-only card queries are listed as executable dependencies.
    // Unresolved sources stay explicit and block that page from claiming completeness.
    public static class BallyCardPageDependencyCatalog
    {
        private static readonly BallyCardPageDependencyRow[] rows = Build();
        public static IList<BallyCardPageDependencyRow> All()
        { return Array.AsReadOnly(rows); }

        public static BallyCardPageDependencyRow Find(string pageKey)
        {
            for (int i = 0; i < rows.Length; i++) if (rows[i].PageKey == pageKey) return rows[i];
            return null;
        }

        public static IList<BallyDependencyDefinition> CreateBatchDefinitions(string pageKey)
        {
            var row = Find(pageKey);
            if (row == null) throw new ArgumentException("Unknown card page: " + pageKey);
            var result = new List<BallyDependencyDefinition>();
            foreach (int cmd in row.CardCommands)
            {
                var d = Definition(cmd);
                d.LifetimeMs = d.Kind == BallyDependencyKind.Static ? long.MaxValue : 4001L;
                result.Add(d);
            }
            return result.AsReadOnly();
        }

        private static BallyDependencyDefinition Definition(int cmd)
        {
            var d = new BallyDependencyDefinition { Id = "cmd" + cmd + ":primary", Command = cmd };
            switch (cmd)
            {
                case 20100:
                    d.Kind = BallyDependencyKind.Static; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = d.MaxLength = 14; break;
                case 54:
                    d.Kind = BallyDependencyKind.ActiveQuery; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = 1; d.MaxLength = 64;
                    d.Validate = a => Array.TrueForAll(a, v => v >= 0 && v <= char.MaxValue); break;
                case 20105:
                    d.Kind = BallyDependencyKind.Session; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = 32; d.MaxLength = 346;
                    d.Validate = a => a[26] >= 0 && a[26] <= 157 && a.Length == 32 + a[26] * 2 && a[30] == 1 && a[2] == 0; break;
                case 20001:
                    d.Kind = BallyDependencyKind.Push; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = 8; d.MaxLength = 128; d.Validate = a => (a.Length - 8) % 6 == 0; break;
                case 40001:
                    d.Kind = BallyDependencyKind.Push; d.ExpectedSource = 4; d.ExpectedTarget = 1; d.MinLength = 14; d.MaxLength = 32; break;
                case 20002:
                    d.Kind = BallyDependencyKind.ActiveQuery; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = 42; d.MaxLength = 128; break;
                case 20016:
                    d.Kind = BallyDependencyKind.ActiveQuery; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = d.MaxLength = 65; break;
                case 20509:
                    d.Kind = BallyDependencyKind.ActiveQuery; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = d.MaxLength = 84; break;
                case 20508:
                    d.Kind = BallyDependencyKind.ActiveQuery; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = 9; d.MaxLength = 10; break;
                case 20503:
                    d.Kind = BallyDependencyKind.ActiveQuery; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = d.MaxLength = 41; break;
                case 20502:
                    d.Kind = BallyDependencyKind.ActiveQuery; d.ExpectedSource = 2; d.ExpectedTarget = 1; d.MinLength = 2; d.MaxLength = 3; break;
                default: throw new ArgumentException("Unconfirmed card command " + cmd);
            }
            return d;
        }

        private static BallyCardPageDependencyRow Row(string key, string pages, int[] cmds, params string[] unresolved)
        { return new BallyCardPageDependencyRow { PageKey = key, TargetPages = pages, CardCommands = cmds, UnresolvedRequirements = unresolved }; }

        public static BallyCardPageDependencyRow ForLeaf(string leaf)
        {
            switch (leaf)
            {
                case "Master Accounting": return Find("MachineMaster");
                case "Period Accounting": return Find("MachinePeriod");
                case "Machine Info Setup": return Find("MachineInfo");
                case "Door Button IO Diagnostics": return Find("DoorButtonIO");
                case "Progressive Wins History": return Find("ProgressiveHistory");
                case "Voucher In History": case "Voucher Out History": case "Voucher Reject History": return Find("VoucherHistory");
            }
            foreach (var row in rows) if (row.TargetPages == leaf) return row;
            return null;
        }

        private static BallyCardPageDependencyRow[] Build()
        {
            int[] game = { 20016, 20100, 20105, 20001, 20002 };
            return new[] {
                Row("GameMaster","Game Master",game,"20016 account-to-player/credit-balance口径待同窗复算"),
                Row("GamePeriod","Game Period",game,"同GameMaster；周期基线需绑定设备/重置起点"),
                Row("PrizeMaster","Prize Master",game,"普通赔付/累进奖/外部奖励的分类结算来源未确认"),
                Row("PrizePeriod","Prize Period",game,"同PrizeMaster；按局/周期结算来源未确认"),
                Row("MachineMaster","Machine Master",new[]{20509,20508,20503,20016,20105,20100,20002},"20509实卡-2无有效表；20503槽序与第10字protocol待确认；20016仅同口径核对"),
                Row("MachinePeriod","Machine Period",new[]{20509,20508,20503,20016,20105,20100,20002},"同MachineMaster；成功表计与同源基线样本待提供"),
                Row("BillAccounting","Bill Accounting",new[]{20509,20502,40001,20100,20105,20002},"币种/倍率/面额表待确认；20509实卡无表；20502零样本"),
                Row("BillInHistory","Bill In History",new[]{20509,20502,40001},"最终入箱确认事件及交易号未确认"),
                Row("ProtocolAccounting","Protocol Accounting",new[]{20508,20502,20100,20105,20001,20002,20016},"20508第10字及就绪链路样本待确认"),
                Row("JurisdictionLimits","Jurisdiction Limits",new[]{20100,20105,20002},"监管辖区字段、赔率表版本及适用性待确认"),
                Row("GameSetup","Game Setup",new[]{20100,20105,20002},"理论RTP/赔率表版本未确认；筹码配置非货币面额"),
                Row("CreditSetup","Credit Setup",new[]{20100,20105,20002},"货币面额与筹码倍率/监管限额待确认"),
                Row("Version","Version Information",new[]{54,20001,20002,20100},"55 USN两个字请求无响应；设备归属待确认"),
                Row("MachineInfo","Machine Info",new[]{54,20001,20002,20100},"硬件唯一序列号来源未确认；人工板号不得替代"),
                Row("DeviceSetup","Device Setup",new[]{54,20001,20002,20100},"设备配置/硬表分配接口未确认"),
                Row("HardMeterSetup","Hard Meter Setup",new[]{20509,20001,20002},"20509实卡-2；六表位固定名/增量接口待确认"),
                Row("GameDiagnostics","Game Diagnostics",new[]{20105,20001,40001,20502,20508},"门极性/故障分类/在线忙暂存故障样本待确认"),
                Row("DoorButtonIO","Door Button IO",new[]{20105,20001,40001,20502,20508},"各门位号/极性/测试键优先级待确认"),
                Row("PrinterTest","Printer Test",new[]{20105,20001,40001,20502,20508},"打印执行回执/故障恢复样本待确认；未发送打印动作"),
                Row("BillValidatorTest","Bill Validator Test",new[]{20105,20001,40001,20502,20508},"吞退钞/暂存/入箱确认样本待确认"),
                Row("SecurityAccounting","Security Accounting",new[]{20001,40001,20502,20508},"断电清零/门事件/错分类历史未确认"),
                Row("ErrorAccounting","Error Accounting",new[]{20001,40001,20502,20508},"6+9类故障累计及发生/解除事件未确认"),
                Row("EventHistory","Event History",new[]{20001,40001,20502,20508},"设备历史与去重键未确认；仅本地记录不得冒充卡端"),
                Row("GameEventHistory","Game Event History",new[]{20001,40001,20502,20508},"设备/局号/Revision关联未确认"),
                Row("GamePlayHistory","Game Play History",new[]{20105,20508},"卡端历史/补读/局号交易号关联未确认"),
                Row("CashOutHistory","Cash Out History",new[]{20105,20508},"20508事务状态样本未确认；历史本地路径不得冒充卡端"),
                Row("HandPayHistory","Hand Pay History",new[]{20105,20508},"手付完成/票据状态/撤销事件未确认"),
                Row("VoucherHistory","Voucher History",new[]{20105,20508},"票据状态、原因码、确认撤销事件未确认"),
                Row("BonusHistory","Bonus History",new[]{20105,20508},"奖励类型/金额/来源/支付方式/结算事件未确认"),
                Row("ProgressiveHistory","Progressive History",new[]{20105,20508},"累进奖中奖历史及奖池金额来源未确认"),
                Row("ClearPeriod","Clear Period Accounting",new[]{20100,20105,20001,20002,20016,20508,20509},"专用清期事务/基线/审计未重新取得全部有效快照前禁止提交")
            };
        }
    }
}
