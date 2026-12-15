using System;
using UnityEngine;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        private static readonly Color CabinetPreviewColor = new Color32(255, 219, 126, 255);

        private static string CabinetPreviewBody(string path)
        {
            string route = path.Replace('\n', ' ');
            string leaf = route.Substring(route.LastIndexOf('/') + 1);
            switch (leaf)
            {
                case "Cashout":
                    return "Credit (units)    1,250\nPayout method    Ticket\nRequest status    Awaiting confirmation";
                case "PayTableTestDisplay":
                    return "Game    Single-zero roulette\nPaytable    89\nWinning number    21\nStraight-up total return    32";
                case "Language":
                    return "Player language    English (US)\nCabinet language    English (US)\nInstalled languages    1";
                case "Setup":
                    return "Game    Single-zero roulette\nPaytable    89\nAttract    Enabled\nAutoPlay    Enabled\nDouble Up    Disabled";
                case "LIMITS":
                case "Auto Config Denoms":
                    return "Denomination    1 cent\nMinimum wager    1 credit\nMaximum wager    99 credits\nSpot limit    99 credits";
                case "IP1":
                case "IP2":
                case "DHCPExt":
                    return "Interface    Ethernet\nAddress    192.0.2.10\nNetwork prefix    /24\nAddress method    Static";
                case "Serial":
                case "ComPortDisplay":
                    return "Port    COM1\nProtocol    SAS\nConnection    Offline\nMessages received    0";
                case "Certificates":
                case "CertificatesDisplay":
                    return "Certificate    DEMO-CERT-01\nIssuer    Demo CA\nValid until    2030-01-01";
                case "DeviceSetup":
                case "ConfigBills":
                case "CoinAcpSetup":
                case "HardMeter":
                    return "Bill acceptor    Enabled\nTicket printer    Enabled\nCoin acceptor    Not installed\nHard meter inputs    4";
                case "TouchScreen2":
                case "TouchScreen3":
                case "TouchScreen4":
                    return "Screen    " + leaf.Substring(11) + "\nTouch controller    Unassigned\nCalibration    0 / 5 targets";
                case "MachineDataSetup":
                    return "Machine ID    DEMO-001\nLocation    Test floor\nReport profile    Standard";
                case "PowerSave":
                    return "Display timeout    30 minutes\nDisplay wake    On input";
                case "Sound":
                    return "Master volume    10\nGame volume    8\nExternal volume    1";
                case "FeatureControl":
                    return "Feature    Single-zero roulette\nLicense    DEMO-LICENSE\nStatus    Preview";
                case "Audit":
                case "BitCodes":
                    return "Report profile    Standard\nConfiguration set    DEMO-01\nAudit entries    3";
            }

            if (route.Contains("/Scheduler") || leaf.EndsWith("Schedule", StringComparison.Ordinal))
                return "Day    Monday\nStart    08:00\nEnd    20:00\nScheduled game    Single-zero roulette";
            if (route.Contains("/Commands/") || route.Contains("/OutOfService/") ||
                leaf == "ResetMeters" || leaf == "Print Audit Report" || leaf == "ClearBCPeriodAccounting" ||
                leaf == "LoadNextGame" || leaf == "Export" || leaf == "Capture GMHist")
                return "Target    DEMO-001\nRequest status    Awaiting confirmation\nLast execution    —";
            if (route.Contains("Voucher"))
                return "Ticket    DEMO-1042\nType    Cash out\nValue    125 credits\nRecorded time    10:24";
            if (route.Contains("Jackpot") || route.Contains("Progressive"))
                return "Link    DEMO-LINK\nLevel    1\nCurrent value    1,250 credits\nLast award    500 credits";
            if (route.Contains("/History/") || leaf.EndsWith("History", StringComparison.Ordinal))
                return "Time           Record           Status\n10:24          DEMO-003     Complete\n10:16          DEMO-002     Closed\n10:04          DEMO-001     Open";
            if (route.Contains("/Accounting/"))
                return "Period    Demo shift\nRounds    140\nWagered    1,250 credits\nPaid wins    1,115 credits\nBill input    200 units";
            if (route.Contains("/Peripheral/InputOutput/"))
                return "Inputs    00000000 00000020\nPrinter status    Ready\nBill acceptor status    Idle";
            if (route.Contains("/Diagnostics/"))
                return "Device    DEMO-001\nDiagnostic status    Ready\nChecks run    3\nLast error    None";
            if (route.Contains("/Setup/") || route.Contains("/BankController/") || route.Contains("/SBD/") ||
                leaf == "localController")
                return "Device    DEMO-001\nConfiguration    Standard\nConnection    Offline";

            return "Cabinet    DEMO-001\nRecord    DEMO-01\nStatus    Preview";
        }

        private static string CabinetReportSample(MenuComponent part)
        {
            switch (part.key)
            {
                case "BillList": return "$1     2\n$2     1\n$5     4\n$10    8\n$20    3\n$50    0\n$100   1\n$200   0\n$500   0";
                case "BillPeriodList": return "$1     1\n$2     0\n$5     2\n$10    3\n$20    1\n$50    0\n$100   0\n$200   0\n$500   0";
                case "ACB_BillMainTotal": return "19";
                case "ACB_BillPeriodTotal": return "7";
                case "JurisdictionLimitsList": return "Minimum denomination    1 cent\nMaximum wager    99 credits\nMaximum spot wager    99 credits";
                case "CommI_ProtocolName":
                case "AFT_ProtocolName": return "SAS";
                case "CommII_ProtocolName": return "None";
                case "ACF_MoneyPlayed":
                case "ACD_MoneyPlayed": return "1250";
                case "ACF_MoneyWon":
                case "ACF_TotalMoneyWon":
                case "ACD_MoneyWon": return "1115";
                case "ACF_BillInput": return "264";
                case "ACF_TotalGamesPlayed": return "140";
                case "ACF_MachineYield": return "135";
                case "ACF_MachineHold": return "10.80%";
                case "ACF_MachineWgtTheoPct": return "89.00%";
            }
            if (part.type == "lookupLabel" && (part.key.Contains("Last") || part.key.EndsWith("Reset", StringComparison.Ordinal)))
                return "2025-01-15 10:00";
            if (part.key.EndsWith("Pct", StringComparison.Ordinal))
                return "0.00%";
            return "0";
        }
    }
}
