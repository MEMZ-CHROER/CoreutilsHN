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
    /// GNU nano 风格编辑器：以 MainDisplayOverrideEXE 形式接管 Display 块，
    /// 支持键盘输入、光标移动、查找、保存，外观尽量贴近 GNU nano。
    /// 持有键盘焦点时终端输入被挂起；点击 Display 块获焦、点击终端块还焦。
    /// </summary>
    internal sealed class NanoExe : ExeModule, MainDisplayOverrideEXE
    {
        internal string FilePath = "";
        internal List<string> Lines = new List<string>();
        internal int CursorLine = 0;
        internal int CursorCol = 0;
        internal int TopLine = 0;
        internal bool Marking = false;
        internal int MarkLine = 0, MarkCol = 0;
        internal string FindStr = "";
        internal bool FindOpen = false;
        internal bool FindActive = false;
        internal int FindResultLine = -1;
        internal int ScrollLeft = 0;
        internal bool Changed = false;
        internal bool ExitRequest = false;

        // 状态消息（右下角显示，保存/找不到等提示，几秒后消失）
        internal string StatusMsg = "";
        internal float StatusTimer = 0f;

        // 渲染区缓存（点击检测用）
        private Rectangle _lastBodyRect;

        // 供焦点系统判断"点击是否落在 Display 块"
        internal static Rectangle? LastDisplayRect;

        private static readonly Color NanoBg = new Color(24, 24, 30);
        private static readonly Color NanoFg = new Color(220, 224, 230);
        private static readonly Color NanoTitle = new Color(120, 200, 255);
        private static readonly Color NanoHelp = new Color(150, 160, 175);
        private static readonly Color NanoHelpBold = new Color(255, 255, 255);
        private static readonly Color NanoCursor = new Color(255, 255, 255);
        private static readonly Color NanoSel = new Color(60, 90, 160);
        private static readonly Color NanoTitleBar = new Color(60, 90, 130);
        private static readonly Color NanoTitleText = new Color(235, 240, 245);
        private static readonly Color NanoHiBg = new Color(70, 110, 60);
        private static readonly Color NanoHiFg = new Color(240, 250, 240);
        private static readonly Color NanoStatusOk = new Color(140, 220, 140);
        private static readonly Color NanoStatusErr = new Color(230, 110, 110);
        private static readonly Color NanoUnfocused = new Color(110, 120, 135);

        public NanoExe(Rectangle location, OS os, string path)
            : base(location, os)
        {
            IdentifierName = "nano";
            this.ramCost = 60;
            DisplayOverrideIsActive = true;
            this.FilePath = path ?? "";
            if (!string.IsNullOrEmpty(path))
            {
                Folder dir;
                var fe = Fs.ResolveFile(os, path, out dir);
                if (fe != null)
                {
                    Lines = new List<string>(Fs.SplitLines(fe.data));
                    if (Lines.Count == 0) Lines.Add("");
                }
            }
            if (Lines.Count == 0) Lines.Add("");
        }

        public bool DisplayOverrideIsActive { get; set; }

        public override void LoadContent()
        {
            base.LoadContent();
        }

        public override void Draw(float t)
        {
            base.Draw(t);
        }

        public override void Update(float t)
        {
            base.Update(t);
            if (this.StatusTimer > 0f) this.StatusTimer -= t;
            if (!this.DisplayOverrideIsActive) return;

            bool focused = FocusManager.Get(this.os) == this;
            if (focused) this.HandleKeyboard();
            if (this.ExitRequest)
            {
                FocusManager.Clear(this.os, this);
                FocusManager.Set(this.os, null);
                this.isExiting = true;
                this.Completed();
            }
        }

        public override void Killed()
        {
            FocusManager.Clear(this.os, this);
            FocusManager.Set(this.os, null);
            base.Killed();
        }

        private bool KeyHit(Keys k)
        {
            var cur = GuiData.getKeyboadState();
            var last = GuiData.getLastKeyboadState();
            return cur.IsKeyDown(k) && !last.IsKeyDown(k);
        }

        private bool KeyDown(Keys k)
        {
            return GuiData.getKeyboadState().IsKeyDown(k);
        }

        private void ShowStatus(string msg, bool error)
        {
            this.StatusMsg = msg;
            this.StatusTimer = 3f;
        }

        private void HandleKeyboard()
        {
            var os = this.os;
            if (os == null) return;

            // Find prompt mode
            if (this.FindOpen)
            {
                if (KeyHit(Keys.Enter))
                {
                    this.FindActive = !string.IsNullOrEmpty(this.FindStr);
                    if (this.FindActive)
                        this.DoFind();
                    this.FindOpen = false;
                }
                else if (KeyHit(Keys.Escape))
                {
                    this.FindOpen = false;
                }
                else if (KeyHit(Keys.Back))
                {
                    if (this.FindStr.Length > 0) this.FindStr = this.FindStr.Substring(0, this.FindStr.Length - 1);
                }
                else
                {
                    char? c = GetPrintableChar();
                    if (c != null) this.FindStr += c.Value;
                }
                return;
            }

            bool ctrl = KeyDown(Keys.LeftControl) || KeyDown(Keys.RightControl);

            // Ctrl combos
            if (ctrl && KeyHit(Keys.S)) { SaveFile(); return; }
            if (ctrl && KeyHit(Keys.O)) { SaveFile(); return; }
            if (ctrl && KeyHit(Keys.X)) { this.ExitRequest = true; return; }
            if (ctrl && KeyHit(Keys.W)) { this.FindOpen = true; return; }
            if (ctrl && KeyHit(Keys.K))
            {
                if (this.Lines.Count > 1)
                {
                    this.Lines.RemoveAt(this.CursorLine);
                    if (this.CursorLine >= this.Lines.Count) this.CursorLine = this.Lines.Count - 1;
                    if (this.CursorCol > this.Lines[this.CursorLine].Length) this.CursorCol = this.Lines[this.CursorLine].Length;
                    this.Changed = true;
                }
                else
                {
                    this.Lines[this.CursorLine] = "";
                    this.CursorCol = 0;
                    this.Changed = true;
                }
                return;
            }
            if (ctrl && KeyHit(Keys.A)) { this.MarkLine = this.CursorLine; this.MarkCol = this.CursorCol; this.Marking = !this.Marking; return; }
            if (ctrl && KeyHit(Keys.C)) { CutSelection(); return; }
            if (ctrl && KeyHit(Keys.U)) { PasteClipboard(); return; }
            if (ctrl && KeyHit(Keys.Y)) { MovePage(-1); return; }
            if (ctrl && KeyHit(Keys.V)) { MovePage(1); return; }
            if (ctrl && KeyHit(Keys.G)) { ShowStatus("^G Help: arrows move ^W find ^O save ^X exit", false); return; }
            if (ctrl && KeyHit(Keys.D)) { DeleteCursorChar(); return; }

            // navigation
            if (KeyHit(Keys.Left)) { MoveCursor(-1, 0); return; }
            if (KeyHit(Keys.Right)) { MoveCursor(1, 0); return; }
            if (KeyHit(Keys.Up)) { MoveCursor(0, -1); return; }
            if (KeyHit(Keys.Down)) { MoveCursor(0, 1); return; }
            if (KeyHit(Keys.Home)) { this.CursorCol = 0; return; }
            if (KeyHit(Keys.End)) { this.CursorCol = this.Lines[this.CursorLine].Length; return; }
            if (KeyHit(Keys.PageUp)) { MovePage(-1); return; }
            if (KeyHit(Keys.PageDown)) { MovePage(1); return; }
            if (KeyHit(Keys.Delete)) { DeleteCursorChar(); return; }
            if (KeyHit(Keys.Back)) { Backspace(); return; }
            if (KeyHit(Keys.Tab)) { InsertText("    "); return; }

            // Enter = 换行（在光标处断行）
            if (KeyHit(Keys.Enter))
            {
                SplitLineAtCursor();
                return;
            }

            char? ch = GetPrintableChar();
            if (ch != null) { InsertChar(ch.Value); return; }
        }

        private void SplitLineAtCursor()
        {
            string line = this.Lines[this.CursorLine];
            if (this.CursorCol > line.Length) this.CursorCol = line.Length;
            string tail = line.Substring(this.CursorCol);
            this.Lines[this.CursorLine] = line.Substring(0, this.CursorCol);
            this.Lines.Insert(this.CursorLine + 1, tail);
            this.CursorLine++;
            this.CursorCol = 0;
            this.Changed = true;
            this.EnsureVisible();
        }

        private char? GetPrintableChar()
        {
            var cur = GuiData.getKeyboadState();
            var last = GuiData.getLastKeyboadState();
            // 字母 / 数字
            for (int k = 0; k <= 25; k++)
            {
                Keys key = (Keys)('A' + k);
                if (cur.IsKeyDown(key) && !last.IsKeyDown(key))
                    return (char)('a' + k);
            }
            // 小键盘数字
            if (cur.IsKeyDown(Keys.NumPad0) && !last.IsKeyDown(Keys.NumPad0)) return '0';
            for (int k = 0; k <= 9; k++)
            {
                Keys key = (Keys)((int)Keys.NumPad1 + k);
                if (cur.IsKeyDown(key) && !last.IsKeyDown(key)) return (char)('0' + k);
            }
            // 主键盘数字
            for (int k = 0; k <= 9; k++)
            {
                Keys key = (Keys)((int)Keys.D0 + k);
                if (cur.IsKeyDown(key) && !last.IsKeyDown(key)) return (char)('0' + k);
            }
            if (cur.IsKeyDown(Keys.Space) && !last.IsKeyDown(Keys.Space)) return ' ';
            char MapPunct(Keys k)
            {
                switch (k)
                {
                    case Keys.OemComma: return ',';
                    case Keys.OemPeriod: return '.';
                    case Keys.OemMinus: return '-';
                    case Keys.OemPlus: return '+';
                    case Keys.OemQuestion: return '?';
                    case Keys.OemSemicolon: return ';';
                    case Keys.OemQuotes: return '"';
                    case Keys.OemTilde: return '`';
                    case Keys.OemOpenBrackets: return '[';
                    case Keys.OemCloseBrackets: return ']';
                    case Keys.OemBackslash: return '\\';
                    case Keys.OemPipe: return '|';
                    default: return '\0';
                }
            }
            Keys[] punct = {
                Keys.OemComma, Keys.OemPeriod, Keys.OemMinus, Keys.OemPlus, Keys.OemQuestion,
                Keys.OemSemicolon, Keys.OemQuotes, Keys.OemTilde, Keys.OemOpenBrackets,
                Keys.OemCloseBrackets, Keys.OemBackslash, Keys.OemPipe
            };
            foreach (var pk in punct)
            {
                if (cur.IsKeyDown(pk) && !last.IsKeyDown(pk))
                    return MapPunct(pk);
            }
            return null;
        }

        private void InsertChar(char c)
        {
            InsertText(c.ToString());
        }

        private void InsertText(string s)
        {
            string line = this.Lines[this.CursorLine];
            if (this.CursorCol > line.Length) this.CursorCol = line.Length;
            this.Lines[this.CursorLine] = line.Substring(0, this.CursorCol) + s + line.Substring(this.CursorCol);
            this.CursorCol += s.Length;
            this.Changed = true;
        }

        private void Backspace()
        {
            string line = this.Lines[this.CursorLine];
            if (this.CursorCol > 0)
            {
                this.Lines[this.CursorLine] = line.Substring(0, this.CursorCol - 1) + line.Substring(this.CursorCol);
                this.CursorCol--;
            }
            else if (this.CursorLine > 0)
            {
                string prev = this.Lines[this.CursorLine - 1];
                this.CursorCol = prev.Length;
                this.Lines[this.CursorLine - 1] = prev + line;
                this.Lines.RemoveAt(this.CursorLine);
                this.CursorLine--;
            }
            this.Changed = true;
            this.EnsureVisible();
        }

        private void DeleteCursorChar()
        {
            string line = this.Lines[this.CursorLine];
            if (this.CursorCol < line.Length)
            {
                this.Lines[this.CursorLine] = line.Substring(0, this.CursorCol) + line.Substring(this.CursorCol + 1);
            }
            else if (this.CursorLine < this.Lines.Count - 1)
            {
                this.Lines[this.CursorLine] = line + this.Lines[this.CursorLine + 1];
                this.Lines.RemoveAt(this.CursorLine + 1);
            }
            this.Changed = true;
        }

        private void MoveCursor(int dx, int dy)
        {
            int nl = this.CursorLine + dy;
            if (nl < 0) nl = 0;
            if (nl >= this.Lines.Count) nl = this.Lines.Count - 1;
            int nc = this.CursorCol + dx;
            if (nc < 0) nc = 0;
            int max = this.Lines[nl].Length;
            if (nc > max) nc = max;
            this.CursorLine = nl;
            this.CursorCol = nc;
            this.EnsureVisible();
        }

        private void MovePage(int dir)
        {
            int visible = Math.Max(1, this.RowsVisible);
            this.CursorLine = Math.Max(0, Math.Min(this.CursorLine + dir * visible, this.Lines.Count - 1));
            this.EnsureVisible();
        }

        private int LineHeight => 12;

        // 上一次渲染出的可见行数 / body 区域（EnsureVisible 与渲染共用）
        private int RowsVisible { get; set; }

        private void EnsureVisible()
        {
            int rowsVisible = Math.Max(1, this.RowsVisible);
            if (this.CursorLine < this.TopLine) this.TopLine = this.CursorLine;
            if (this.CursorLine >= this.TopLine + rowsVisible) this.TopLine = this.CursorLine - rowsVisible + 1;
            if (this.TopLine < 0) this.TopLine = 0;
        }

        private void CutSelection()
        {
            // ^C 在 nano 中是"复制整行"语义（用 ^K 剪切、^U 粘贴）
            string line = this.Lines[this.CursorLine];
            this.NanoClipboard = line;
            ShowStatus("[ Copied " + (this.CursorLine + 1) + " line ]", false);
        }

        private string NanoClipboard = "";

        private void PasteClipboard()
        {
            string clip = this.NanoClipboard;
            if (string.IsNullOrEmpty(clip))
            {
                ShowStatus("[ Clipboard empty ]", true);
                return;
            }
            var parts = Fs.SplitLines(clip);
            string line = this.Lines[this.CursorLine];
            if (this.CursorCol > line.Length) this.CursorCol = line.Length;
            string head = line.Substring(0, this.CursorCol);
            string tail = line.Substring(this.CursorCol);
            // 第一段接到光标前，最后一段与光标后内容合并，中间段逐行插入
            this.Lines[this.CursorLine] = head + parts[0];
            for (int i = 1; i < parts.Length; i++)
                this.Lines.Insert(this.CursorLine + i, parts[i]);
            this.CursorLine += parts.Length - 1;
            this.Lines[this.CursorLine] += tail;
            this.CursorCol = head.Length + parts[parts.Length - 1].Length;
            this.Changed = true;
            this.EnsureVisible();
        }

        private void DoFind()
        {
            if (string.IsNullOrEmpty(this.FindStr)) { this.FindResultLine = -1; return; }
            int from = this.CursorLine;
            for (int i = 0; i < this.Lines.Count; i++)
            {
                int idx = from + i;
                if (idx >= this.Lines.Count) idx -= this.Lines.Count;
                int pos = this.Lines[idx].IndexOf(this.FindStr, StringComparison.OrdinalIgnoreCase);
                if (pos >= 0)
                {
                    this.FindResultLine = idx;
                    this.CursorLine = idx;
                    this.CursorCol = pos;
                    this.EnsureVisible();
                    return;
                }
            }
            this.FindResultLine = -1;
            ShowStatus("\"" + this.FindStr + "\" not found", true);
        }

        private void SaveFile()
        {
            var osRef = this.os;
            if (string.IsNullOrEmpty(this.FilePath))
                this.FilePath = "untitled";
            if (!Fs.CanWrite(osRef))
            {
                ShowStatus("[ Permission denied ]", true);
                return;
            }
            var sb = new StringBuilder();
            for (int i = 0; i < this.Lines.Count; i++)
            {
                sb.Append(this.Lines[i]);
                if (i < this.Lines.Count - 1) sb.Append('\n');
            }
            string data = sb.ToString();
            Folder dirRef;
            var fe = Fs.ResolveFile(osRef, this.FilePath, out dirRef);
            if (fe != null)
            {
                fe.data = data;
            }
            else
            {
                // 新文件：按 FilePath 所在目录落盘（绝对/相对路径均正确），而非固定当前目录
                if (dirRef == null)
                {
                    ShowStatus("[ " + Fs.DirName(this.FilePath) + ": No such directory ]", true);
                    return;
                }
                dirRef.files.Add(new FileEntry(data, Fs.BaseName(this.FilePath)));
            }
            this.Changed = false;
            ShowStatus("[ Wrote " + this.Lines.Count + " lines ]", false);
        }

        public override void Completed()
        {
            base.Completed();
        }

        // ── 绘制 ────────────────────────────
        public void RenderMainDisplay(Rectangle dest, SpriteBatch sb)
        {
            if (!this.DisplayOverrideIsActive)
            {
                if (Button.doButton(590000001, dest.X + 3, dest.Y + 3, 120, 22,
                    LocaleTerms.Loc("Open Nano"), new Color?(Color.Gray)))
                {
                    this.DisplayOverrideIsActive = true;
                }
                return;
            }

            // 点击 Display 块 → 获得焦点
            bool focused = FocusManager.Get(this.os) == this;
            Point mp = GuiData.getMousePoint();
            LastDisplayRect = dest;
            if (!focused && GuiData.mouseWasPressed() && dest.Contains(mp))
                FocusManager.Set(this.os, this);

            var font = GuiData.tinyfont ?? GuiData.detailfont;
            int lh = (int)font.MeasureString("Mg").Y + 1;

            // 布局：标题栏(1行) + 编辑区 + 帮助栏(2行)
            int titleH = lh;
            int footerH = lh * 2;
            int bodyTop = dest.Y + titleH;
            int bodyBottom = dest.Y + dest.Height - footerH;
            int bodyH = Math.Max(lh, bodyBottom - bodyTop);
            int rowsVisible = Math.Max(1, bodyH / lh);
            this.RowsVisible = rowsVisible;
            this._lastBodyRect = new Rectangle(dest.X, bodyTop, dest.Width, bodyH);

            sb.Draw(Utils.white, dest, NanoBg);

            // 标题栏（GNU nano：反白居中）
            string name = this.FilePath;
            if (string.IsNullOrEmpty(name)) name = "New Buffer";
            if (this.Changed) name += " *";
            string title = "GNU nano 1.0" + (this.Marking ? "   [ Mark ]" : "");
            var titleRect = new Rectangle(dest.X, dest.Y, dest.Width, titleH);
            sb.Draw(Utils.white, titleRect, NanoTitleBar);
            Vector2 ts = font.MeasureString(title);
            sb.DrawString(font, title, new Vector2(dest.X + (dest.Width - ts.X) / 2f, dest.Y + 1), NanoTitleText);
            if (!focused)
                sb.DrawString(font, "[click]", new Vector2(dest.X + 4, dest.Y + 1), NanoUnfocused);

            // 编辑区
            var body = new Rectangle(dest.X, bodyTop, dest.Width, bodyH);
            sb.Draw(Utils.white, body, new Color(10, 10, 14));
            this.EnsureVisible();

            int textLeft = dest.X + 6;

            for (int i = 0; i < rowsVisible; i++)
            {
                int li = this.TopLine + i;
                if (li >= this.Lines.Count) break;
                int rowY = bodyTop + i * lh;
                string line = this.Lines[li];

                // 当前行淡高亮
                if (li == this.CursorLine)
                    sb.Draw(Utils.white, new Rectangle(dest.X, rowY, dest.Width, lh), new Color(28, 30, 40));

                // 标记选择
                if (this.Marking &&
                    ((li >= this.MarkLine && li <= this.CursorLine) ||
                     (li >= this.CursorLine && li <= this.MarkLine)))
                    sb.Draw(Utils.white, new Rectangle(dest.X, rowY, dest.Width, lh), NanoSel);

                if (line.Length == 0) continue;

                // 横向滚动
                if (li == this.CursorLine)
                {
                    float curX = MeasureWidth(font, line, 0, this.CursorCol);
                    float viewW = dest.Width - (textLeft - dest.X) - 8;
                    while (curX - MeasureWidth(font, line, 0, this.ScrollLeft) > viewW && this.ScrollLeft < this.CursorCol)
                        this.ScrollLeft++;
                    while (this.ScrollLeft > 0 && this.CursorCol < this.ScrollLeft)
                        this.ScrollLeft--;
                }
                int lineStart = this.ScrollLeft;
                string visible = line.Length > lineStart ? line.Substring(lineStart) : "";

                // 查找高亮
                int hiStart = -1, hiLen = 0;
                if (this.FindActive && li == this.FindResultLine && !string.IsNullOrEmpty(this.FindStr))
                {
                    int pos = line.IndexOf(this.FindStr, StringComparison.OrdinalIgnoreCase);
                    if (pos >= 0) { hiStart = pos; hiLen = this.FindStr.Length; }
                }

                float drawX = textLeft;
                bool drewAll = false;
                if (visible.Length > 0)
                {
                    int relHi = hiStart - lineStart;
                    if (hiStart >= 0 && relHi + hiLen > 0)
                    {
                        int preLen = Math.Max(0, Math.Min(relHi, visible.Length));
                        // 匹配起点在窗口左侧时，屏幕内只剩 hiLen+relHi 个字符
                        int onScreen = hiLen + Math.Min(0, relHi);
                        int hiLenV = Math.Max(0, Math.Min(onScreen, visible.Length - preLen));
                        string pre = visible.Substring(0, preLen);
                        if (pre.Length > 0)
                        {
                            sb.DrawString(font, pre, new Vector2(drawX, rowY), focused ? NanoFg : NanoUnfocused);
                            drawX += MeasureWidth(font, line, lineStart, lineStart + preLen);
                        }
                        string hi = visible.Substring(preLen, hiLenV);
                        if (hi.Length > 0)
                        {
                            Vector2 hsz = font.MeasureString(hi);
                            sb.Draw(Utils.white, new Rectangle((int)drawX, rowY, (int)hsz.X + 1, lh), NanoHiBg);
                            sb.DrawString(font, hi, new Vector2(drawX, rowY), NanoHiFg);
                            drawX += hsz.X + 1;
                        }
                        int tailStart = Math.Min(preLen + hiLenV, visible.Length);
                        string tail = visible.Substring(tailStart);
                        if (tail.Length > 0)
                            sb.DrawString(font, tail, new Vector2(drawX, rowY), focused ? NanoFg : NanoUnfocused);
                        drewAll = true;
                    }
                    if (!drewAll)
                        sb.DrawString(font, visible, new Vector2(drawX, rowY), focused ? NanoFg : NanoUnfocused);
                }

                // 光标（下划线式，仅聚焦时）
                if (li == this.CursorLine && focused)
                {
                    float cw = MeasureWidth(font, line, lineStart, this.CursorCol);
                    bool blink = (int)(this.os.timer * 2.5f) % 2 == 0;
                    if (blink)
                        sb.Draw(Utils.white, new Rectangle((int)(textLeft + cw), rowY + lh - 2,
                            Math.Max(2, (int)font.MeasureString("M").X - 2), 2), NanoCursor);
                }
            }

            // 帮助栏
            var f1 = new Rectangle(dest.X, dest.Y + dest.Height - footerH, dest.Width, lh);
            var f2 = new Rectangle(dest.X, dest.Y + dest.Height - lh, dest.Width, lh);
            sb.Draw(Utils.white, f1, new Color(6, 6, 8));
            sb.Draw(Utils.white, f2, new Color(6, 6, 8));
            DrawKeyLine(sb, font, "^G Help  ^O WriteOut  ^W Whereis  ^K Cut   ^C Copy", f1, lh);
            DrawKeyLine(sb, font, "^X Exit  ^J Justify   ^A Mark      ^U Paste ^V Next", f2, lh);

            // 文件名：右下角
            Vector2 nameSize = font.MeasureString(name);
            sb.Draw(Utils.white, new Rectangle(
                dest.Right - (int)nameSize.X - 8, f2.Y, (int)nameSize.X + 6, lh), new Color(20, 40, 20));
            sb.DrawString(font, name,
                new Vector2(dest.Right - nameSize.X - 5, f2.Y + 1),
                this.Changed ? NanoStatusOk : NanoHelp);

            // 状态/查找行：编辑区底部
            if (this.StatusTimer > 0f && !string.IsNullOrEmpty(this.StatusMsg))
            {
                var stRect = new Rectangle(dest.X, bodyBottom - lh, dest.Width, lh);
                sb.Draw(Utils.white, stRect, Color.Black * 0.7f);
                sb.DrawString(font, this.StatusMsg, new Vector2(stRect.X + 4, stRect.Y + 1),
                    this.StatusMsg.Contains("not found") || this.StatusMsg.Contains("empty") ? NanoStatusErr : NanoStatusOk);
            }
            else if (this.FindOpen)
            {
                var promptRect = new Rectangle(dest.X, bodyBottom - lh, dest.Width, lh);
                sb.Draw(Utils.white, promptRect, Color.Black * 0.85f);
                sb.DrawString(font, "Search: " + this.FindStr + "_", new Vector2(promptRect.X + 4, promptRect.Y + 1), NanoFg);
            }

            // close button（标题栏右侧）
            if (Button.doButton(590000002, dest.X + dest.Width - 30, dest.Y + 1, 26, titleH - 2,
                "X", new Color?(new Color(120, 50, 50))))
            {
                FocusManager.Clear(this.os, this);
                FocusManager.Set(this.os, null);
                this.ExitRequest = true;
            }
        }

        private static float MeasureWidth(SpriteFont font, string line, int from, int to)
        {
            if (to <= from || from >= line.Length) return 0;
            int end = Math.Min(to, line.Length);
            var sb2 = new StringBuilder();
            for (int i = from; i < end; i++)
                sb2.Append(line[i] == '\t' ? "    " : line[i].ToString());
            return font.MeasureString(sb2.ToString()).X;
        }

        private static void DrawKeyLine(SpriteBatch sb, SpriteFont font, string text, Rectangle rect, int lh)
        {
            int x = rect.X + 4;
            int y = rect.Y + 1;
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '^' && i + 1 < text.Length)
                {
                    string key = text.Substring(i, 2);
                    Vector2 ks = font.MeasureString(key);
                    sb.Draw(Utils.white, new Rectangle(x - 1, y, (int)ks.X + 2, lh - 2), NanoHelpBold);
                    sb.DrawString(font, key, new Vector2(x, y), Color.Black);
                    x += (int)ks.X + 3;
                    i += 2;
                }
                else
                {
                    sb.DrawString(font, text[i].ToString(), new Vector2(x, y), NanoHelp);
                    x += (int)font.MeasureString(text[i].ToString()).X + 1;
                    i++;
                }
            }
        }
    }

    internal static class NanoCommand
    {
        internal static void Register()
        {
            Commands.Add("nano", Run);
            Commands.Add("pico", Run);
            Commands.Add("vi", Run);
        }

        private static int Run(Ctx c, string[] args)
        {
            string path = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("-")) continue;
                path = args[i];
            }
            var os = c.Os;
            if (os == null)
            {
                c.Err.WriteLine("nano: no OS instance");
                return 1;
            }

            int y = os.ram.bounds.Y + RamModule.contentStartOffset;
            for (int i = 0; i < os.exes.Count; i++)
                y += os.exes[i].bounds.Height;
            var location = new Rectangle(os.ram.bounds.X, y, RamModule.MODULE_WIDTH, (int)OS.EXE_MODULE_HEIGHT);

            var nano = new NanoExe(location, os, path);

            if (os.ramAvaliable < nano.ramCost)
            {
                c.Err.WriteLine("nano: insufficient memory");
                return 1;
            }

            os.delayer.Post(ActionDelayer.NextTick(), delegate
            {
                os.addExe(nano);
                // 打开即持有键盘焦点
                FocusManager.Set(os, nano);
            });

            if (path != null)
            {
                c.Out.WriteLine("nano: editing " + path + " (Display block)");
            }
            else
            {
                c.Out.WriteLine("nano: new untitled file (Display block)");
            }
            return 0;
        }
    }
}
