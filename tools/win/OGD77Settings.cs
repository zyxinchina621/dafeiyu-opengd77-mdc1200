using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace OGD77Settings
{
    public class ComboItem
    {
        public int Value;
        public string Text;
        public ComboItem(int v, string t) { Value = v; Text = t; }
        public override string ToString() { return Text; }
    }

    public class MainForm : Form
    {
        const int SETTINGS_ADDR = 0x604B;
        const int SETTINGS_LEN = 112;
        const int SETTINGS_SECTOR = 6;
        const int QUICKKEYS_ADDR = 0x7524;
        const int QUICKKEYS_LEN = 20;

        ComboBox portCombo;
        Button btnRefresh, btnRead, btnWrite, btnBackup, btnOpen, btnRestore, btnRollback;
        string backupDir;
        ToolStripStatusLabel lblStatus;
        TabControl tabs;
        byte[] data;
        byte[] originalData;
        byte[] quickkeys;
        List<Action> loaders = new List<Action>();
        List<Action<byte[]>> savers = new List<Action<byte[]>>();
        List<CheckBox> bitBoxes = new List<CheckBox>();
        int[] bitNumbers;
        Label lblBitsRaw;
        TextBox txtQuickKeys;
        NumericUpDown numCycles;
        Label lblCyclesHint;
        ComboBox cmbPretime;
        GroupBox grpEdit;

        public MainForm()
        {
            Text = "OpenGD77 设置编辑器（MD-UV390 等）";
            Width = 980;
            Height = 800;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            backupDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "OGD77设置备份");
            try { Directory.CreateDirectory(backupDir); } catch { }
            BuildUi();
            RefreshPorts();
            SetEditingEnabled(false);
            UpdateStatus("请连接手台 USB 并选择串口，然后点“读取手台”。");
        }

        void BuildUi()
        {
            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 46;
            top.Padding = new Padding(10, 8, 10, 8);

            Label lp = new Label();
            lp.Text = "串口：";
            lp.AutoSize = true;
            lp.Location = new Point(10, 15);
            top.Controls.Add(lp);

            portCombo = new ComboBox();
            portCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            portCombo.Location = new Point(52, 11);
            portCombo.Width = 110;
            top.Controls.Add(portCombo);

            btnRefresh = MakeButton("刷新串口", 170, 9, 80, 28);
            btnRefresh.Click += delegate { RefreshPorts(); };
            top.Controls.Add(btnRefresh);

            btnRead = MakeButton("读取手台", 262, 9, 92, 28);
            btnRead.Click += delegate { DoRead(); };
            top.Controls.Add(btnRead);

            btnWrite = MakeButton("写入手台", 362, 9, 92, 28);
            btnWrite.Click += delegate { DoWrite(); };
            top.Controls.Add(btnWrite);

            btnBackup = MakeButton("备份到文件…", 466, 9, 104, 28);
            btnBackup.Click += delegate { DoBackup(); };
            top.Controls.Add(btnBackup);

            btnOpen = MakeButton("打开备份…", 578, 9, 96, 28);
            btnOpen.Click += delegate { DoOpen(); };
            top.Controls.Add(btnOpen);

            btnRestore = MakeButton("一键恢复…", 684, 9, 100, 28);
            btnRestore.Click += delegate { DoRestore(false); };
            top.Controls.Add(btnRestore);

            btnRollback = MakeButton("回滚上次", 792, 9, 92, 28);
            btnRollback.Click += delegate { DoRestore(true); };
            top.Controls.Add(btnRollback);

            Controls.Add(top);

            StatusStrip ss = new StatusStrip();
            lblStatus = new ToolStripStatusLabel();
            lblStatus.Text = "";
            lblStatus.Spring = true;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            ss.Items.Add(lblStatus);
            Controls.Add(ss);

            tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            Controls.Add(tabs);
            tabs.BringToFront();

            TabPage tab1 = new TabPage("常用（MDC / 声音 / 显示）");
            tab1.AutoScroll = true;
            tabs.TabPages.Add(tab1);
            TabPage tab2 = new TabPage("DMR / 扫描 / 省电");
            tab2.AutoScroll = true;
            tabs.TabPages.Add(tab2);
            TabPage tab3 = new TabPage("高级（位标志 / 快捷设置）");
            tab3.AutoScroll = true;
            tabs.TabPages.Add(tab3);

            int y = 8;
            y = AddMdcGroup(tab1, y);
            y = AddTsGroup(tab1, y);
            y = AddSoundGroup(tab1, y);
            y = AddDisplayGroup(tab1, y);

            y = 8;
            y = AddDmrGroup(tab2, y);
            y = AddScanGroup(tab2, y);
            y = AddOtherGroup(tab2, y);

            y = 8;
            AddBitsGroup(tab3, y);
        }

        Button MakeButton(string text, int x, int y, int w, int h)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.UseVisualStyleBackColor = true;
            return b;
        }

        GroupBox MakeGroup(Control parent, string title, ref int y, int height)
        {
            GroupBox g = new GroupBox();
            g.Text = title;
            g.Location = new Point(10, y);
            g.Width = 900;
            g.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            g.Height = height;
            parent.Controls.Add(g);
            y += height + 8;
            return g;
        }

        TableLayoutPanel MakeGrid(GroupBox g, int rows)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.Padding = new Padding(8, 6, 8, 6);
            t.ColumnCount = 4;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < rows; i++)
                t.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            g.Controls.Add(t);
            return t;
        }

        void Place(TableLayoutPanel t, int row, int pair, string label, Control ctl)
        {
            int col = pair * 2;
            if (label != null)
            {
                Label l = new Label();
                l.Text = label;
                l.TextAlign = ContentAlignment.MiddleLeft;
                l.AutoSize = true;
                l.Anchor = AnchorStyles.Left;
                t.Controls.Add(l, col, row);
            }
            ctl.Dock = DockStyle.None;
            ctl.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            t.Controls.Add(ctl, col + 1, row);
        }

        ComboBox MakeCombo()
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            return c;
        }

        ComboBox MakeEnumField(TableLayoutPanel t, int row, int pair, string label, int off, ComboItem[] items)
        {
            ComboBox c = MakeCombo();
            for (int i = 0; i < items.Length; i++) c.Items.Add(items[i]);
            Place(t, row, pair, label, c);
            loaders.Add(delegate {
                int v = data[off];
                int sel = -1;
                for (int i = 0; i < c.Items.Count; i++) if (((ComboItem)c.Items[i]).Value == v) sel = i;
                c.SelectedIndex = sel;
            });
            savers.Add(delegate(byte[] d) {
                if (c.SelectedIndex >= 0) d[off] = (byte)((ComboItem)c.SelectedItem).Value;
            });
            return c;
        }

        NumericUpDown MakeNumField(TableLayoutPanel t, int row, int pair, string label, int off, int min, int max, bool signed)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max;
            Place(t, row, pair, label, n);
            loaders.Add(delegate {
                int v = signed ? (int)(sbyte)data[off] : (int)data[off];
                if (v < n.Minimum) v = (int)n.Minimum;
                if (v > n.Maximum) v = (int)n.Maximum;
                n.Value = v;
            });
            savers.Add(delegate(byte[] d) {
                int v = (int)n.Value;
                d[off] = signed ? unchecked((byte)(sbyte)v) : (byte)v;
            });
            return n;
        }

        NumericUpDown MakeU16Field(TableLayoutPanel t, int row, int pair, string label, int off, int min, int max)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max;
            Place(t, row, pair, label, n);
            loaders.Add(delegate { int v = BitConverter.ToUInt16(data, off); if (v < min) v = min; if (v > max) v = max; n.Value = v; });
            savers.Add(delegate(byte[] d) { byte[] b = BitConverter.GetBytes((ushort)n.Value); Buffer.BlockCopy(b, 0, d, off, 2); });
            return n;
        }

        NumericUpDown MakeScaledField(TableLayoutPanel t, int row, int pair, string label, int off, double offset, double mult, decimal minVal, decimal maxVal, decimal step)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = minVal; n.Maximum = maxVal; n.Increment = step;
            n.DecimalPlaces = (step == Math.Truncate(step)) ? 0 : 1;
            Place(t, row, pair, label, n);
            loaders.Add(delegate {
                double val = offset + ((double)data[off]) * mult;
                if (val < (double)minVal) val = (double)minVal;
                if (val > (double)maxVal) val = (double)maxVal;
                n.Value = (decimal)Math.Round(val, n.DecimalPlaces);
            });
            savers.Add(delegate(byte[] d) {
                double val = (double)n.Value;
                int raw = (int)Math.Round((val - offset) / mult);
                if (raw < 0) raw = 0;
                if (raw > 255) raw = 255;
                d[off] = (byte)raw;
            });
            return n;
        }

        NumericUpDown MakeU32Field(TableLayoutPanel t, int row, int pair, string label, int off, int min, int max)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max;
            Place(t, row, pair, label, n);
            loaders.Add(delegate { uint v = BitConverter.ToUInt32(data, off); if (v < (uint)min) v = (uint)min; if (v > (uint)max) v = (uint)max; n.Value = v; });
            savers.Add(delegate(byte[] d) { byte[] b = BitConverter.GetBytes((uint)n.Value); Buffer.BlockCopy(b, 0, d, off, 4); });
            return n;
        }

        int AddMdcGroup(TabPage page, int y)
        {
            GroupBox g = MakeGroup(page, "MDC1200 信令（GP338 风格）", ref y, 140);
            TableLayoutPanel t = MakeGrid(g, 3);

            MakeEnumField(t, 0, 0, "MDC 信令（发送时机）", 66, new ComboItem[] {
                new ComboItem(0, "关"), new ComboItem(1, "前置"), new ComboItem(2, "后置"), new ComboItem(3, "前后置") });

            numCycles = new NumericUpDown();
            numCycles.Minimum = 0; numCycles.Maximum = 8;
            Place(t, 0, 1, "MDC 前导（周期，1 档≈47ms）", numCycles);

            ComboBox ptt = null;
            foreach (Control c in t.Controls) if (c is ComboBox) ptt = (ComboBox)c;

            cmbPretime = MakeCombo();
            for (int v = 0; v <= 500; v += 50) cmbPretime.Items.Add(new ComboItem(v, v == 0 ? "0 ms（无）" : v + " ms"));
            Place(t, 1, 0, "MDC 预延迟（仅前置/前后置）", cmbPretime);

            TextBox mdcid = new TextBox();
            mdcid.MaxLength = 4;
            Place(t, 1, 1, "MDC ID（十六进制，与手台一致）", mdcid);
            loaders.Add(delegate { mdcid.Text = BitConverter.ToUInt16(data, 64).ToString("X4"); });
            savers.Add(delegate(byte[] d) {
                string s = (mdcid.Text ?? "").Trim();
                if (s.StartsWith("0x") || s.StartsWith("0X")) s = s.Substring(2);
                ushort v;
                if (!ushort.TryParse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out v))
                    throw new Exception("MDC ID 必须是 4 位十六进制，例如 1958");
                byte[] b = BitConverter.GetBytes(v);
                Buffer.BlockCopy(b, 0, d, 64, 2);
            });

            lblCyclesHint = new Label();
            lblCyclesHint.Text = "0=无前导，1=原版 47ms，4=187ms，8=373ms";
            lblCyclesHint.AutoSize = true;
            lblCyclesHint.TextAlign = ContentAlignment.MiddleLeft;
            Place(t, 2, 0, null, lblCyclesHint);
            t.SetColumnSpan(lblCyclesHint, 3);

            loaders.Add(delegate {
                int stored = data[67] & 0x0F;
                int cycles = stored >= 1 ? stored - 1 : 0;
                if (cycles < 0) cycles = 0;
                if (cycles > 8) cycles = 8;
                numCycles.Value = cycles;
                int preMs = (data[67] >> 4) * 50;
                int sel = preMs / 50;
                if (sel < 0) sel = 0;
                if (sel > 10) sel = 10;
                cmbPretime.SelectedIndex = sel;
            });
            savers.Add(delegate(byte[] d) {
                int cycles = (int)numCycles.Value;
                int steps = cmbPretime.SelectedIndex < 0 ? 0 : cmbPretime.SelectedIndex;
                d[67] = (byte)(((steps & 0x0F) << 4) | ((cycles + 1) & 0x0F));
            });
            return y;
        }

        int AddTsGroup(TabPage page, int y)
        {
            GroupBox g = MakeGroup(page, "时隙覆盖（tsManualOverride；0=不覆盖，1=用 TS1，2=用 TS2）", ref y, 104);
            TableLayoutPanel t = MakeGrid(g, 2);
            ComboBox[] cbs = new ComboBox[3];
            string[] names = { "信道模式", "VFO A", "VFO B" };
            for (int ch = 0; ch < 3; ch++)
            {
                ComboBox c = MakeCombo();
                c.Items.Add(new ComboItem(0, "不覆盖"));
                c.Items.Add(new ComboItem(1, "强制 TS1"));
                c.Items.Add(new ComboItem(2, "强制 TS2"));
                c.Items.Add(new ComboItem(3, "无效值(3)"));
                Place(t, 0, ch == 0 ? 0 : 0, null, c); // dummy
                t.Controls.Remove(c);
                Place(t, ch < 2 ? 0 : 1, 0, null, c);
                if (ch < 2)
                {
                    // relabel: row0 has two pairs; put channel and VFO A side-by-side
                }
                cbs[ch] = c;
            }
            // Rebuild simple layout: remove controls and add properly
            t.Controls.Clear();
            t.RowCount = 2; t.ColumnCount = 6;
            t.ColumnStyles.Clear();
            for (int i = 0; i < 3; i++) { t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168)); }
            t.RowStyles.Clear(); t.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); t.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            for (int ch = 0; ch < 3; ch++)
            {
                int col = ch * 2;
                Label l = new Label(); l.Text = names[ch]; l.TextAlign = ContentAlignment.MiddleLeft; l.AutoSize = true; l.Anchor = AnchorStyles.Left;
                t.Controls.Add(l, col, 0);
                cbs[ch].Dock = DockStyle.None;
                cbs[ch].Anchor = AnchorStyles.Left | AnchorStyles.Right;
                t.Controls.Add(cbs[ch], col + 1, 0);
            }
            Label hint = new Label();
            hint.Text = "以前误触 * 键会在这里留下覆盖值；改成“不覆盖”即可恢复跟信道码盘走。";
            hint.AutoSize = false;
            hint.Dock = DockStyle.Fill;
            hint.TextAlign = ContentAlignment.MiddleLeft;
            t.Controls.Add(hint, 0, 1);
            t.SetColumnSpan(hint, 6);

            loaders.Add(delegate {
                int tso = BitConverter.ToUInt16(data, 62);
                for (int ch = 0; ch < 3; ch++) cbs[ch].SelectedIndex = (tso >> (2 * ch)) & 0x03;
            });
            savers.Add(delegate(byte[] d) {
                int tso = BitConverter.ToUInt16(d, 62);
                for (int ch = 0; ch < 3; ch++)
                {
                    int v = cbs[ch].SelectedIndex < 0 ? 0 : cbs[ch].SelectedIndex;
                    tso = (tso & ~(0x03 << (2 * ch))) | ((v & 3) << (2 * ch));
                }
                byte[] b = BitConverter.GetBytes((ushort)tso);
                Buffer.BlockCopy(b, 0, d, 62, 2);
            });
            return y;
        }

        int AddSoundGroup(TabPage page, int y)
        {
            GroupBox g = MakeGroup(page, "声音 / 提示音", ref y, 164);
            TableLayoutPanel t = MakeGrid(g, 4);
            MakeEnumField(t, 0, 0, "音频提示模式", 99, new ComboItem[] {
                new ComboItem(0, "静音"), new ComboItem(1, "蜂鸣"), new ComboItem(2, "蜂鸣（无按键音）"),
                new ComboItem(3, "语音提示 1"), new ComboItem(4, "语音提示 2"), new ComboItem(5, "语音提示 3") });
            MakeScaledField(t, 0, 1, "蜂鸣音量（dB）", 72, 6, -3, -24, 6, 3);
            MakeScaledField(t, 1, 0, "DMR 麦克风增益（dB）", 73, -15, 3, -15, 30, 3);
            MakeScaledField(t, 1, 1, "FM 麦克风增益（dB）", 74, -12, 3, -12, 33, 3);
            MakeNumField(t, 2, 0, "VOX 阈值（0=关，3~30）", 97, 0, 30, false);
            MakeScaledField(t, 2, 1, "VOX 尾音（秒，0.5~5.0）", 98, 0, 0.5, 0.5m, 5.0m, 0.5m);
            MakeScaledField(t, 3, 0, "发射超时提示（秒，0=关）", 71, 0, 5, 0m, 20m, 5m);
            return y;
        }

        int AddDisplayGroup(TabPage page, int y)
        {
            GroupBox g = MakeGroup(page, "显示 / 背光", ref y, 164);
            TableLayoutPanel t = MakeGrid(g, 4);
            MakeEnumField(t, 0, 0, "背光模式", 75, new ComboItem[] {
                new ComboItem(0, "自动"), new ComboItem(1, "跟随静噪"), new ComboItem(2, "手动"),
                new ComboItem(3, "按键点亮"), new ComboItem(4, "关闭") });
            MakeNumField(t, 0, 1, "背光超时（秒，0=常亮）", 76, 0, 255, false);
            MakeNumField(t, 1, 0, "显示对比度", 77, -128, 127, true);
            MakeNumField(t, 1, 1, "背光亮度（日间 %）", 78, 0, 100, true);
            MakeNumField(t, 2, 0, "背光亮度（夜间 %）", 79, 0, 100, true);
            MakeNumField(t, 2, 1, "背光关闭时亮度 %", 80, 0, 100, true);
            MakeEnumField(t, 3, 0, "扩展信息显示", 82, new ComboItem[] {
                new ComboItem(0, "关"), new ComboItem(1, "显示时隙 (TS)"),
                new ComboItem(2, "显示功率 (PWR)"), new ComboItem(3, "时隙+功率都显示") });
            MakeEnumField(t, 3, 1, "发射频率限制（频段限制）", 83, new ComboItem[] {
                new ComboItem(0, "关（不限制）"), new ComboItem(1, "开（旧默认业余频段）"),
                new ComboItem(2, "CPS（用 CPS 里的频率范围）") });
            return y;
        }

        int AddDmrGroup(TabPage page, int y)
        {
            GroupBox g = MakeGroup(page, "DMR 设置", ref y, 194);
            TableLayoutPanel t = MakeGrid(g, 5);
            MakeEnumField(t, 0, 0, "DMR 目标过滤", 90, new ComboItem[] {
                new ComboItem(0, "无"), new ComboItem(1, "仅 TG"), new ComboItem(2, "仅私有呼叫/DC"), new ComboItem(3, "接收组") });
            MakeNumField(t, 0, 1, "DMR 捕获超时（秒，2~90）", 91, 2, 90, false);
            MakeEnumField(t, 1, 0, "CC/TS 过滤", 92, new ComboItem[] {
                new ComboItem(0, "无"), new ComboItem(1, "仅 CC"), new ComboItem(2, "仅 TS"), new ComboItem(3, "CC + TS") });
            MakeEnumField(t, 1, 1, "模拟过滤", 93, new ComboItem[] {
                new ComboItem(0, "无"), new ComboItem(1, "CSS/亚音") });
            MakeEnumField(t, 2, 0, "私有呼叫 privateCalls", 94, new ComboItem[] {
                new ComboItem(0, "关"), new ComboItem(1, "开"), new ComboItem(2, "仅 PTT") });
            MakeEnumField(t, 2, 1, "联系人显示优先级", 95, new ComboItem[] {
                new ComboItem(0, "Ct/DB/TA"), new ComboItem(1, "DB/Ct/TA"),
                new ComboItem(2, "TA/Ct/DB"), new ComboItem(3, "TA/DB/Ct") });
            MakeEnumField(t, 3, 0, "联系人拆分方式 splitContact", 96, new ComboItem[] {
                new ComboItem(0, "仅单行"), new ComboItem(1, "两行"), new ComboItem(2, "自动") });
            ComboItem[] agcItems = new ComboItem[9];
            agcItems[0] = new ComboItem(0, "关");
            for (int i = 1; i <= 8; i++) agcItems[i] = new ComboItem(i, ((i - 1) * 3) + " dB");
            MakeEnumField(t, 3, 1, "DMR 接收 AGC（dB）", 86, agcItems);
            MakeEnumField(t, 4, 0, "热点类型 hotspotType", 87, new ComboItem[] {
                new ComboItem(0, "关"), new ComboItem(1, "MMDVM"), new ComboItem(2, "BlueDV") });
            return y;
        }

        int AddScanGroup(TabPage page, int y)
        {
            GroupBox g = MakeGroup(page, "扫描 / 省电 / 其他", ref y, 194);
            TableLayoutPanel t = MakeGrid(g, 5);
            MakeEnumField(t, 0, 0, "扫描暂停模式", 84, new ComboItem[] {
                new ComboItem(0, "保持 (Hold)"), new ComboItem(1, "暂停 (Pause)"), new ComboItem(2, "停止 (Stop)") });
            MakeNumField(t, 0, 1, "扫描延迟（秒，1~30）", 85, 1, 30, false);
            MakeScaledField(t, 1, 0, "扫描步进（ms，30 + 档×30）", 88, 30, 30, 30m, 480m, 30m);
            MakeNumField(t, 1, 1, "省电等级 ecoLevel (0-5)", 105, 0, 5, false);
            MakeEnumField(t, 2, 0, "自动关机 APO（分钟）", 106, new ComboItem[] {
                new ComboItem(0, "关"), new ComboItem(1, "30 分钟"), new ComboItem(2, "60 分钟"),
                new ComboItem(3, "90 分钟"), new ComboItem(4, "120 分钟"), new ComboItem(6, "180 分钟") });
            MakeScaledField(t, 2, 1, "自动锁定（分钟，0=关）", 109, 0, 0.5, 0m, 15m, 0.5m);
            MakeScaledField(t, 3, 0, "键盘长按计时（秒）", 107, 0, 0.1, 0m, 9.0m, 0.1m);
            MakeScaledField(t, 3, 1, "键盘重复计时（秒）", 108, 0, 0.1, 0m, 9.0m, 0.1m);
            MakeEnumField(t, 4, 0, "GPS 模式", 110, new ComboItem[] {
                new ComboItem(0, "无 GPS / 未检测到"), new ComboItem(1, "关"), new ComboItem(2, "开"),
                new ComboItem(3, "开 + NMEA"), new ComboItem(4, "开 + 记录日志") });
            MakeNumField(t, 4, 1, "时区码（UTC=64；加 128=本地标志）", 12, 0, 255, false);
            return y;
        }

        int AddOtherGroup(TabPage page, int y)
        {
            GroupBox g = MakeGroup(page, "静噪 / 发射 / 提示音", ref y, 164);
            TableLayoutPanel t = MakeGrid(g, 4);
            MakeNumField(t, 0, 0, "静噪 VHF", 102, 0, 255, false);
            MakeNumField(t, 0, 1, "静噪 200M", 103, 0, 255, false);
            MakeNumField(t, 1, 0, "静噪 UHF", 104, 0, 255, false);
            MakeEnumField(t, 1, 1, "发射功率档位", 70, new ComboItem[] {
                new ComboItem(0, "50 mW"), new ComboItem(1, "250 mW"), new ComboItem(2, "500 mW"),
                new ComboItem(3, "750 mW"), new ComboItem(4, "1 W"), new ComboItem(5, "2 W"),
                new ComboItem(6, "3 W"), new ComboItem(7, "5 W"), new ComboItem(8, "10 W"),
                new ComboItem(9, "自定义 userPower") });

            ComboBox cbTx = MakeCombo();
            cbTx.Items.Add(new ComboItem(0, "无")); cbTx.Items.Add(new ComboItem(1, "开始")); cbTx.Items.Add(new ComboItem(2, "结束")); cbTx.Items.Add(new ComboItem(3, "开始+结束"));
            Place(t, 2, 0, "发射提示音（DMR TX）", cbTx);
            ComboBox cbRx = MakeCombo();
            cbRx.Items.Add(new ComboItem(0, "无")); cbRx.Items.Add(new ComboItem(1, "载波")); cbRx.Items.Add(new ComboItem(2, "讲话")); cbRx.Items.Add(new ComboItem(3, "载波+讲话"));
            Place(t, 2, 1, "接收提示音（RX）", cbRx);
            ComboBox cbTb = MakeCombo();
            cbTb.Items.Add(new ComboItem(0, "仅结束")); cbTb.Items.Add(new ComboItem(1, "开始+结束"));
            Place(t, 3, 0, "讲话开始提示音（talker begin）", cbTb);
            loaders.Add(delegate {
                int opts = data[13];
                cbTx.SelectedIndex = opts & 3;
                cbRx.SelectedIndex = (opts >> 2) & 3;
                cbTb.SelectedIndex = (opts >> 4) & 1;
            });
            savers.Add(delegate(byte[] d) {
                int opts = d[13] & ~0x1F;
                if (cbTx.SelectedIndex >= 0) opts |= cbTx.SelectedIndex & 3;
                if (cbRx.SelectedIndex >= 0) opts |= (cbRx.SelectedIndex & 3) << 2;
                if (cbTb.SelectedIndex >= 0) opts |= (cbTb.SelectedIndex & 1) << 4;
                d[13] = (byte)opts;
            });
            t.SetColumnSpan(cbTb, 1);
            MakeU32Field(t, 3, 1, "覆盖 TG/PC（overrideTG，0=无）", 16, 0, 0x3FFFFFF);
            return y;
        }

        void AddBitsGroup(TabPage page, int y)
        {
            int[] bits = { 0, 1, 3, 4, 5, 6, 7, 9, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 25 };
            string[] labels = {
                "0  屏幕反色 (INVERSE_VIDEO)",
                "1  PTT 保持 (PTT_LATCH)：按一下持续发射，再按停止",
                "3  顶部显示电池电压 (BATTERY_VOLTAGE_IN_HEADER)",
                "4  设置已更新提示 (SETTINGS_UPDATED)：内部标志，别动",
                "5  VFO 收发频率锁定 (TX_RX_FREQ_LOCK)：勾选=改接收频率时发射不跟着变",
                "6  关闭所有 LED (ALL_LEDS_DISABLED)",
                "7  开机自动扫描 (SCAN_ON_BOOT_ENABLED)",
                "9  卫星手动/自动 (SATELLITE_MANUAL_AUTO)：勾选=自动",
                "12 忽略 DMR CRC (DMR_CRC_IGNORED)：勾选=不校验语音 CRC",
                "13 自动关机+射频 (APO_WITH_RF)：收发/射频活动也重置自动关机计时",
                "14 安全开机 (SAFE_POWER_ON)：开机必须按住 SK1，否则关机",
                "15 自动夜间模式 (AUTO_NIGHT)",
                "16 自动夜间覆盖 (AUTO_NIGHT_OVERRIDE)：运行状态位，别手动改",
                "17 自动夜间白天 (AUTO_NIGHT_DAYTIME)：运行状态位，别手动改",
                "18 可视音量 (VISUAL_VOLUME)：调音量时显示音量条",
                "19 第二语言 (SECONDARY_LANGUAGE)：中文固件里勾选=中文，不勾=English",
                "20 距离排序 (SORT_CHANNEL_DISTANCE)",
                "21 显示距离 (DISPLAY_CHANNEL_DISTANCE)",
                "25 模拟场强表 (DISPLAY_RSSI_METER)"
            };
            GroupBox g = MakeGroup(page, "高级：bitfieldOptions 位标志（不知道含义的不要动）", ref y, 28 + bits.Length * 24 + 55);
            bitNumbers = bits;
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.AutoScroll = true;
            g.Controls.Add(p);
            int cy = 22;
            for (int i = 0; i < bits.Length; i++)
            {
                CheckBox cb = new CheckBox();
                cb.Text = labels[i];
                cb.Location = new Point(14, cy);
                cb.AutoSize = true;
                p.Controls.Add(cb);
                bitBoxes.Add(cb);
                cy += 24;
            }
            lblBitsRaw = new Label();
            lblBitsRaw.AutoSize = true;
            lblBitsRaw.Location = new Point(14, cy + 6);
            p.Controls.Add(lblBitsRaw);

            loaders.Add(delegate {
                uint bitsVal = BitConverter.ToUInt32(data, 36);
                for (int i = 0; i < bitNumbers.Length; i++) bitBoxes[i].Checked = (bitsVal & (1u << bitNumbers[i])) != 0;
                lblBitsRaw.Text = "原始 bitfieldOptions = 0x" + bitsVal.ToString("X8");
            });
            savers.Add(delegate(byte[] d) {
                uint bitsVal = BitConverter.ToUInt32(d, 36); // keep unknown bits
                for (int i = 0; i < bitNumbers.Length; i++)
                {
                    uint mask = 1u << bitNumbers[i];
                    if (bitBoxes[i].Checked) bitsVal |= mask; else bitsVal &= ~mask;
                }
                byte[] b = BitConverter.GetBytes(bitsVal);
                Buffer.BlockCopy(b, 0, d, 36, 4);
            });

            GroupBox gq = MakeGroup(page, "快捷设置 quickkeys（0x7524，20 字节，只读显示；修改可后续加）", ref y, 72);
            txtQuickKeys = new TextBox();
            txtQuickKeys.Multiline = true;
            txtQuickKeys.ReadOnly = true;
            txtQuickKeys.Dock = DockStyle.Fill;
            txtQuickKeys.Font = new Font("Consolas", 9F);
            gq.Controls.Add(txtQuickKeys);
        }

        void SetEditingEnabled(bool en)
        {
            tabs.Enabled = en;
            btnWrite.Enabled = en;
            btnBackup.Enabled = en;
            btnOpen.Enabled = true;
        }

        void UpdateStatus(string s)
        {
            lblStatus.Text = s;
            Application.DoEvents();
        }

        void RefreshPorts()
        {
            portCombo.Items.Clear();
            string[] ports = SerialPort.GetPortNames();
            Array.Sort(ports);
            foreach (string p in ports) portCombo.Items.Add(p);
            if (portCombo.Items.Count > 0)
            {
                // prefer highest COM number (often the USB radio)
                portCombo.SelectedIndex = portCombo.Items.Count - 1;
            }
        }

        string GetPort()
        {
            if (portCombo.SelectedItem == null) throw new Exception("未选择串口");
            return portCombo.SelectedItem.ToString();
        }

        byte[] Xfer(string port, byte[] req, int expect, int timeoutMs)
        {
            using (SerialPort sp = new SerialPort(port, 115200, Parity.None, 8, StopBits.One))
            {
                sp.ReadTimeout = 500;
                sp.WriteTimeout = 1000;
                sp.DtrEnable = true;
                sp.RtsEnable = true;
                sp.Open();
                Thread.Sleep(60);
                sp.DiscardInBuffer();
                sp.Write(req, 0, req.Length);
                MemoryStream ms = new MemoryStream();
                byte[] buf = new byte[4096];
                int waited = 0;
                while (waited < timeoutMs && ms.Length < expect)
                {
                    if (sp.BytesToRead > 0)
                    {
                        int n = sp.Read(buf, 0, Math.Min(buf.Length, sp.BytesToRead));
                        ms.Write(buf, 0, n);
                    }
                    else
                    {
                        Thread.Sleep(5);
                        waited += 5;
                    }
                }
                return ms.ToArray();
            }
        }

        byte[] ReadSettings(string port)
        {
            byte[] req = new byte[] { 0x52, 0x02, 0x00, 0x00, (byte)(SETTINGS_ADDR >> 8), (byte)(SETTINGS_ADDR & 0xFF), 0x00, (byte)SETTINGS_LEN };
            byte[] r = Xfer(port, req, 3 + SETTINGS_LEN, 2000);
            if (r.Length < 3 + SETTINGS_LEN || r[0] != 0x52) throw new Exception("读取设置失败（串口无回复或回复异常）");
            byte[] d = new byte[SETTINGS_LEN];
            Buffer.BlockCopy(r, 3, d, 0, SETTINGS_LEN);
            return d;
        }

        byte[] ReadQuickKeys(string port)
        {
            try
            {
                byte[] req = new byte[] { 0x52, 0x02, 0x00, 0x00, (byte)(QUICKKEYS_ADDR >> 8), (byte)(QUICKKEYS_ADDR & 0xFF), 0x00, (byte)QUICKKEYS_LEN };
                byte[] r = Xfer(port, req, 3 + QUICKKEYS_LEN, 2000);
                if (r.Length >= 3 + QUICKKEYS_LEN && r[0] == 0x52)
                {
                    byte[] d = new byte[QUICKKEYS_LEN];
                    Buffer.BlockCopy(r, 3, d, 0, QUICKKEYS_LEN);
                    return d;
                }
            }
            catch { }
            return new byte[QUICKKEYS_LEN];
        }

        void WriteSettings(string port, byte[] d)
        {
            if (d.Length != SETTINGS_LEN) throw new Exception("设置长度错误");
            if (BitConverter.ToUInt32(d, 0) != 0x477B) throw new Exception("magic 不是 0x477B，拒绝写入");
            byte[] r = Xfer(port, new byte[] { 0x58, 0x01, 0x00, 0x00, SETTINGS_SECTOR }, 2, 3000);
            if (r.Length < 2 || r[0] != 0x58 || r[1] != 0x01) throw new Exception("prepare sector 失败");
            byte[] req = new byte[8 + SETTINGS_LEN];
            req[0] = 0x58; req[1] = 0x02; req[2] = 0x00; req[3] = 0x00;
            req[4] = (byte)(SETTINGS_ADDR >> 8); req[5] = (byte)(SETTINGS_ADDR & 0xFF);
            req[6] = 0x00; req[7] = (byte)SETTINGS_LEN;
            Buffer.BlockCopy(d, 0, req, 8, SETTINGS_LEN);
            r = Xfer(port, req, 2, 3000);
            if (r.Length < 2 || r[0] != 0x58 || r[1] != 0x02) throw new Exception("send data 失败");
            r = Xfer(port, new byte[] { 0x58, 0x03 }, 2, 8000);
            if (r.Length < 2 || r[0] != 0x58 || r[1] != 0x03) throw new Exception("write sector 失败（勿断电，稍后重试读取）");
            byte[] back = ReadSettings(port);
            bool same = back.Length == d.Length;
            if (same) for (int i = 0; i < d.Length; i++) if (back[i] != d[i]) { same = false; break; }
            if (!same) throw new Exception("写入后回读不一致！请不要关机，先联系助手");
            try { Xfer(port, new byte[] { 0x43, 0x06, 0x01 }, 1, 1500); } catch { }
        }

        void SaveAutoBackup(byte[] d, string prefix)
        {
            try
            {
                Directory.CreateDirectory(backupDir);
                string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string f1 = Path.Combine(backupDir, prefix + "_" + ts + ".bin");
                File.WriteAllBytes(f1, d);
                File.WriteAllBytes(Path.Combine(backupDir, "latest.bin"), d);
            }
            catch { }
        }

        string DescribeSettings(byte[] d)
        {
            int ptt = d[66];
            string[] pttNames = { "关", "前置", "后置", "前后置" };
            string pttName = ptt >= 0 && ptt < 4 ? pttNames[ptt] : "?";
            int low = d[67] & 0x0F;
            int cyc = low >= 1 ? low - 1 : 0;
            int pre = (d[67] >> 4) * 50;
            int tso = BitConverter.ToUInt16(d, 62);
            return "MDC 信令=" + pttName + "，前导=" + cyc + " 周期，预延迟=" + pre + " ms\n" +
                   "时隙覆盖：信道=" + ((tso >> 4) & 3) + " VFO A=" + (tso & 3) + " VFO B=" + ((tso >> 2) & 3) + "\n" +
                   "MDC ID=" + BitConverter.ToUInt16(d, 64).ToString("X4") + " (hex)";
        }

        void DoRestore(bool useLatest)
        {
            try
            {
                string file;
                if (useLatest)
                {
                    file = Path.Combine(backupDir, "latest.bin");
                    if (!File.Exists(file))
                    {
                        MessageBox.Show(this, "还没有自动备份（先点一次“读取手台”就会生成）：\n" + file, "回滚上次", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                }
                else
                {
                    OpenFileDialog ofd = new OpenFileDialog();
                    ofd.Filter = "设置备份 (*.bin)|*.bin|所有文件 (*.*)|*.*";
                    ofd.InitialDirectory = backupDir;
                    ofd.Title = "选择要恢复的设置备份";
                    if (ofd.ShowDialog(this) != DialogResult.OK) return;
                    file = ofd.FileName;
                }
                byte[] d = File.ReadAllBytes(file);
                if (d.Length != SETTINGS_LEN) throw new Exception("备份文件长度不是 " + SETTINGS_LEN + " 字节");
                if (BitConverter.ToUInt32(d, 0) != 0x477B) throw new Exception("备份文件 magic 不是 0x477B");
                string msg = "将从备份恢复设置到手台并自动重启：\n" + file + "\n\n" + DescribeSettings(d) + "\n\n继续吗？";
                if (MessageBox.Show(this, msg, "确认一键恢复", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                string port = GetPort();
                UpdateStatus("正在从备份恢复（" + file + " → " + port + "）…");
                Cursor = Cursors.WaitCursor;
                WriteSettings(port, d);
                data = d;
                originalData = (byte[])d.Clone();
                SetEditingEnabled(true);
                ApplyToControls();
                UpdateStatus("已从备份恢复并重启手台：" + Path.GetFileName(file));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "恢复失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                UpdateStatus("恢复失败：" + ex.Message);
            }
            finally { Cursor = Cursors.Default; }
        }

        void ApplyToControls()
        {
            foreach (Action a in loaders) a();
            UpdateQuickKeys();
        }

        void UpdateQuickKeys()
        {
            StringBuilder sb = new StringBuilder();
            if (quickkeys == null) { txtQuickKeys.Text = "(未读取)"; return; }
            sb.Append("0x7524: ");
            for (int i = 0; i < quickkeys.Length; i++) { if (i > 0) sb.Append(' '); sb.Append(quickkeys[i].ToString("X2")); }
            sb.Append(Environment.NewLine);
            sb.Append("words: ");
            for (int i = 0; i < QUICKKEYS_LEN / 2; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(BitConverter.ToUInt16(quickkeys, i * 2).ToString("X4"));
            }
            txtQuickKeys.Text = sb.ToString();
        }

        void DoRead()
        {
            try
            {
                string port = GetPort();
                UpdateStatus("正在读取设置（" + port + "）…");
                Cursor = Cursors.WaitCursor;
                byte[] d = ReadSettings(port);
                quickkeys = ReadQuickKeys(port);
                data = d;
                originalData = (byte[])d.Clone();
                SaveAutoBackup(d, "read");
                ApplyToControls();
                SetEditingEnabled(true);
                UpdateStatus("已读取设置（" + port + "），共 " + d.Length + " 字节；已自动备份。可修改后点“写入手台”，或点“回滚上次”。");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "读取失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                UpdateStatus("读取失败：" + ex.Message);
            }
            finally { Cursor = Cursors.Default; }
        }

        void DoWrite()
        {
            if (data == null || originalData == null) return;
            try
            {
                byte[] d = (byte[])originalData.Clone();
                foreach (Action<byte[]> a in savers) a(d);
                if (BitConverter.ToUInt32(d, 0) != 0x477B) throw new Exception("magic 异常");
                if (MessageBox.Show(this, "将把当前界面上的设置写入 flash 并自动重启手台，继续吗？\n\n（请确保没在运行 CPS，手台也没在菜单里操作）", "确认写入", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                string port = GetPort();
                UpdateStatus("正在写入手台（" + port + "）…");
                Cursor = Cursors.WaitCursor;
                WriteSettings(port, d);
                data = d;
                originalData = (byte[])d.Clone();
                ApplyToControls();
                UpdateStatus("写入成功，手台已重启并重新加载设置。");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "写入失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                UpdateStatus("写入失败：" + ex.Message);
            }
            finally { Cursor = Cursors.Default; }
        }

        public void LoadBackupPath(string path)
        {
            byte[] d = File.ReadAllBytes(path);
            if (d.Length != SETTINGS_LEN) throw new Exception("文件长度不是 " + SETTINGS_LEN + " 字节（实际 " + d.Length + "）");
            if (BitConverter.ToUInt32(d, 0) != 0x477B) throw new Exception("文件 magic 不是 0x477B，不是 OpenGD77 设置备份");
            data = d;
            originalData = (byte[])d.Clone();
            SetEditingEnabled(true);
            ApplyToControls();
            UpdateStatus("已打开备份：" + path + "（未写入；改完点“写入手台”才生效）");
        }

        void DoBackup()
        {
            if (originalData == null) return;
            SaveFileDialog sfd = new SaveFileDialog();
            sfd.Filter = "设置备份 (*.bin)|*.bin";
            sfd.InitialDirectory = backupDir;
            sfd.FileName = "OGD77_settings_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".bin";
            if (sfd.ShowDialog(this) == DialogResult.OK)
            {
                File.WriteAllBytes(sfd.FileName, originalData);
                UpdateStatus("已保存备份：" + sfd.FileName);
            }
        }

        void DoOpen()
        {
            OpenFileDialog ofd = new OpenFileDialog();
            ofd.Filter = "设置备份 (*.bin)|*.bin|所有文件 (*.*)|*.*";
            ofd.InitialDirectory = backupDir;
            if (ofd.ShowDialog(this) == DialogResult.OK)
            {
                try
                {
                    LoadBackupPath(ofd.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "打开备份失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainForm f = new MainForm();
            if (args.Length > 0 && File.Exists(args[0]))
            {
                try { f.LoadBackupPath(args[0]); }
                catch (Exception ex) { MessageBox.Show(ex.Message, "打开备份失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
            Application.Run(f);
        }
    }
}
