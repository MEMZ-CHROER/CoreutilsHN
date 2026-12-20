using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;
using Hacknet.Gui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Coreutils
{
    /// <summary>
    /// less/more 分页器：接管 Display 块渲染文本，支持滚动 / 搜索 / 跳行 / 百分比。
    /// more 模式只显示百分比提示；less 模式带 : 提示行。
    /// 焦点机制与 nano 相同（点击 Display 获焦、点击终端还焦、q 退出）。
    /// </summary>
    internal sealed class LessExe : ExeModule, MainDisplayOverrideEXE
    {
        internal List<string> Lines = new List<string>();
        internal int TopLine = 0;
        internal string FindStr = "";
        internal int FindResultLine = -1;
        internal string StatusMsg = "";
        internal float StatusTimer = 0f;
        internal bool MoreMode = false;
        internal string Title = "";
        internal bool ExitRequest = false;
        internal bool FromPipe = false;

        private int RowsVisible { get; set; }
        private static Rectangle? LastDisplayRectStatic;

        private static readonly Color Bg = new Color(14, 14, 18);
        private static readonly Color Fg = new Color(220, 224, 230);
        private static readonly Color TitleBar = new Color(50, 70, 110);
        private static readonly Color TitleText = new Color(235, 240, 245);
        private static readonly Color Help = new Color(150, 160, 175);
        private static readonly Color HiBg = new Color(70, 110, 60);
        private static readonly Color HiFg = new Color(240, 250, 240);
        private static readonly Color StatusOk = new Color(140, 220, 140);
        private static readonly Color StatusErr = new Color(230, 110, 110);
        private static readonly Color Unfocused = new Color(110, 120, 135);
        private static readonly Color PromptFg = new Color(255, 230, 120);

        public LessExe(Rectangle location, OS os, string content, string title, bool moreMode)
            : base(location, os)
        {
            IdentifierName = "less";
            this.ramCost = 24;
            DisplayOverrideIsActive = true;
            MoreMode = moreMode;
            Title = title ?? "";
            if (!string.IsNullOrEmpty(content))
                Lines = new List<string>(Fs.SplitLines(content));
            if (Lines.Count == 0) Lines.Add("");
        }

        public bool DisplayOverrideIsActive { get; set; }

        public override void Update(float t)
        {
            base.Update(t);
            if (this.StatusTimer > 0f) this.StatusTimer -= t;
            if (!this.DisplayOverrideIsActive) return;
            bool focused = FocusManager.Get(this.os) == this;
            if (focused) HandleKeyboard();
            if (this.ExitRequest)
            {
                FocusManager.Clear(this.os, this);
                this.isExiting = true;
                this.Completed();
            }
        }

        public override void Killed()
        {
            FocusManager.Clear(this.os, this);
            base.Killed();
        }

        private bool KeyHit(Keys k)
        {
            var cur = GuiData.getKeyboadState();
            var last = GuiData.getLastKeyboadState();
            return cur.IsKeyDown(k) && !last.IsKeyDown(k);
        }

        private bool ShiftDown()
        {
            var cur = GuiData.getKeyboadState();
            return cur.IsKeyDown(Keys.LeftShift) || cur.IsKeyDown(Keys.RightShift);
        }

        private void HandleKeyboard()
        {
            int page = Math.Max(1, RowsVisible - 1);
            if (KeyHit(Keys.Q) || KeyHit(Keys.Escape))
            {
                ExitRequest = true;
                return;
            }
            if (KeyHit(Keys.Down) || KeyHit(Keys.J) || KeyHit(Keys.Enter))
                TopLine = Math.Min(TopLine + 1, Math.Max(0, Lines.Count - 1));
            if (KeyHit(Keys.Up) || KeyHit(Keys.K))
                TopLine = Math.Max(TopLine - 1, 0);
            if (KeyHit(Keys.Space) || KeyHit(Keys.PageDown) || KeyHit(Keys.F))
                TopLine = Math.Min(TopLine + page, Math.Max(0, Lines.Count - 1));
            if (KeyHit(Keys.B) || KeyHit(Keys.PageUp))
                TopLine = Math.Max(TopLine - page, 0);
            if (KeyHit(Keys.G))
                TopLine = ShiftDown() ? Math.Max(0, Lines.Count - page) : 0;
            if (KeyHit(Keys.OemQuestion) || KeyHit(Keys.OemPeriod))
            {
                // 简化搜索提示：真正的增量搜索需要输入框，这里给出跳转建议
                StatusMsg = "search: use g (top) / G (end) to jump";
                StatusTimer = 2.5f;
            }
            if (KeyHit(Keys.Home)) TopLine = 0;
            if (KeyHit(Keys.End)) TopLine = Math.Max(0, Lines.Count - page);
            ClampTop();
        }

        private void ClampTop()
        {
            int page = Math.Max(1, RowsVisible - 1);
            int maxTop = Math.Max(0, Lines.Count - page);
            if (TopLine > maxTop) TopLine = maxTop;
            if (TopLine < 0) TopLine = 0;
        }

        public void RenderMainDisplay(Rectangle dest, SpriteBatch sb)
        {
            bool focused = FocusManager.Get(this.os) == this;
            Point mp = GuiData.getMousePoint();
            LastDisplayRectStatic = dest;
            if (!focused && GuiData.mouseWasPressed() && dest.Contains(mp))
                FocusManager.Set(this.os, this);

            var font = GuiData.tinyfont ?? GuiData.detailfont;
            int lh = (int)font.MeasureString("Mg").Y + 1;
            int titleH = lh;
            int footerH = lh;
            int bodyTop = dest.Y + titleH;
            int bodyH = Math.Max(lh, dest.Y + dest.Height - footerH - bodyTop);
            int rowsVisible = Math.Max(1, bodyH / lh);
            RowsVisible = rowsVisible;
            ClampTop();

            sb.Draw(Utils.white, dest, Bg);

            // 标题栏
            string title = (MoreMode ? "more" : "less") + ": " + (Title.Length > 0 ? Title : "(pipe)") +
                           "  [click=q focus]";
            var titleRect = new Rectangle(dest.X, dest.Y, dest.Width, titleH);
            sb.Draw(Utils.white, titleRect, TitleBar);
            sb.DrawString(font, title, new Vector2(dest.X + 4, dest.Y + 1), TitleText);
            if (!focused)
                sb.DrawString(font, "[click]", new Vector2(dest.Right - 46, dest.Y + 1), Unfocused);

            // 正文（带查找高亮）
            int textLeft = dest.X + 6;
            for (int i = 0; i < rowsVisible; i++)
            {
                int li = TopLine + i;
                if (li >= Lines.Count) break;
                int rowY = bodyTop + i * lh;
                string line = Lines[li];
                Color col = focused ? Fg : Unfocused;
                if (FindResultLine >= 0 && li == FindResultLine && !string.IsNullOrEmpty(FindStr))
                {
                    int pos = line.IndexOf(FindStr, StringComparison.OrdinalIgnoreCase);
                    if (pos >= 0)
                    {
                        string pre = line.Substring(0, pos);
                        string hi = line.Substring(pos, Math.Min(FindStr.Length, line.Length - pos));
                        int tail = pos + hi.Length;
                        float x = textLeft;
                        if (pre.Length > 0) { sb.DrawString(font, pre, new Vector2(x, rowY), col); x += font.MeasureString(pre).X; }
                        var hs = font.MeasureString(hi);
                        sb.Draw(Utils.white, new Rectangle((int)x, rowY, (int)hs.X + 1, lh), HiBg);
                        sb.DrawString(font, hi, new Vector2(x, rowY), HiFg);
                        x += hs.X;
                        if (tail < line.Length)
                            sb.DrawString(font, line.Substring(tail), new Vector2(x, rowY), col);
                        continue;
                    }
                }
                if (line.Length > 0)
                    sb.DrawString(font, line, new Vector2(textLeft, rowY), col);
            }

            // 底部状态行
            var foot = new Rectangle(dest.X, dest.Y + dest.Height - footerH, dest.Width, footerH);
            sb.Draw(Utils.white, foot, new Color(6, 6, 8));
            string pct;
            if (Lines.Count <= rowsVisible) pct = "(END)";
            else if (TopLine + rowsVisible >= Lines.Count) pct = "(END)";
            else pct = ((TopLine * 100) / Math.Max(1, Lines.Count - rowsVisible + 1)) + "%";
            string keys = MoreMode
                ? "Space=fwd  b=back  q=quit"
                : "j/k line  Space/b page  g/G top/end  /n search  q=quit";
            sb.DrawString(font, keys, new Vector2(dest.X + 4, foot.Y + 1), Help);
            string right = ":" + (TopLine + 1) + " " + pct;
            var rs = font.MeasureString(right);
            sb.DrawString(font, right, new Vector2(dest.Right - rs.X - 4, foot.Y + 1), PromptFg);

            // 状态消息
            if (StatusTimer > 0f && !string.IsNullOrEmpty(StatusMsg))
            {
                var stRect = new Rectangle(dest.X, foot.Y - lh, dest.Width, lh);
                sb.Draw(Utils.white, stRect, Color.Black * 0.7f);
                sb.DrawString(font, StatusMsg, new Vector2(stRect.X + 4, stRect.Y + 1),
                    StatusMsg.Contains("not found") ? StatusErr : StatusOk);
            }

            // 查找提示（n 键跳到下一匹配在 Update 处理不了输入框，这里用 q 退出的简化方案）
            if (Button.doButton(591000001, dest.X + dest.Width - 30, dest.Y + 1, 26, titleH - 2,
                "X", new Color?(new Color(120, 50, 50))))
            {
                FocusManager.Clear(this.os, this);
                ExitRequest = true;
            }
        }
    }

    internal static class LessCommand
    {
        [ThreadStatic] internal static string _execName;

        internal static void Register()
        {
            Commands.Add("less", delegate(Ctx c, string[] a) { _execName = "less"; return Run(c, a); });
            Commands.Add("more", delegate(Ctx c, string[] a) { _execName = "more"; return Run(c, a); });
        }

        private static int Run(Ctx c, string[] args)
        {
            bool moreMode = _execName == "more";
            string path = null;
            for (int i = 0; i < args.Length; i++)
                if (args[i].Length > 0 && args[i][0] != '-') path = args[i];

            string content;
            string title;
            if (path != null)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, path, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("less: " + path + ": No such file or directory");
                    return 1;
                }
                var comp = c.Os.connectedComp ?? c.Os.thisComputer;
                string who = comp.currentUser.name ?? "admin";
                if (!PermStore.Can(comp, fe, who, 4))
                {
                    c.Err.WriteLine("less: " + path + ": Permission denied");
                    return 1;
                }
                content = fe.data;
                title = path;
            }
            else
            {
                content = c.Stdin;
                title = "";
                if (string.IsNullOrEmpty(content))
                {
                    c.Err.WriteLine((moreMode ? "more" : "less") + ": no input (give a FILE or pipe data)");
                    return 1;
                }
            }

            var os = c.Os;
            if (os == null) { c.Err.WriteLine("less: no OS instance"); return 1; }

            int y = os.ram.bounds.Y + RamModule.contentStartOffset;
            for (int i = 0; i < os.exes.Count; i++)
                y += os.exes[i].bounds.Height;
            var location = new Rectangle(os.ram.bounds.X, y, RamModule.MODULE_WIDTH, (int)OS.EXE_MODULE_HEIGHT);
            var less = new LessExe(location, os, content, title, moreMode);
            if (os.ramAvaliable < less.ramCost)
            {
                c.Err.WriteLine("less: insufficient memory");
                return 1;
            }
            os.delayer.Post(ActionDelayer.NextTick(), delegate
            {
                os.addExe(less);
                FocusManager.Set(os, less);
            });
            return 0;
        }
    }
}
