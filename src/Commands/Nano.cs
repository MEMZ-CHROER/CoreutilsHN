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
            this.CursorCol = parts[parts.Length - 1].Length;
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
            Folder dirRef = Fs.ResolveDir(osRef, "");
            if (dirRef == null) return;
            if (string.IsNullOrEmpty(this.FilePath))
                this.FilePath = "untitled";
            var sb = new StringBuilder();
            for (int i = 0; i < this.Lines.Count; i++)
            {
                sb.Append(this.Lines[i]);
                if (i < this.Lines.Count - 1) sb.Append('\n');
            }
            string data = sb.ToString();
            var fe = Fs.ResolveFile(osRef, this.FilePath, out _);
            if (fe != null)
            {
                fe.data = data;
            }
            else
            {
                dirRef.files.Add(new FileEntry(data, Fs.BaseName(this.FilePath)));
            }
            this.Changed = false;
            ShowStatus("[ Wrote " + this.Lines.Count + " lines ]", false);
        }

        public override void Completed()
        {
            base.Completed();
        }

        // ── 绘制 ────────────────────────────────────────────────────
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

            int lh = this.LineHeight;
            int footerH = lh * 2;
            int bodyTop = dest.Y + 2;
            int bodyBottom = dest.Y + dest.Height - footerH - 2;
            int bodyH = bodyBottom - bodyTop;
            int rowsVisible = Math.Max(1, bodyH / lh);
            this.RowsVisible = rowsVisible;
            this._lastBodyRect = new Rectangle(dest.X, bodyTop, dest.Width, bodyH);

            var font = GuiData.tinyfont ?? GuiData.detailfont;

            // background
            sb.Draw(Utils.white, dest, NanoBg);
            var body = new Rectangle(dest.X, bodyTop, dest.Width, bodyH);
            sb.Draw(Utils.white, body, new Color(12, 12, 16));

            // body: lines with line numbers
            this.EnsureVisible();
            for (int i = 0; i < rowsVisible; i++)
            {
                int li = this.TopLine + i;
                if (li >= this.Lines.Count) break;
                int rowY = bodyTop + i * lh;
                var line = this.Lines[li];
                var lineRect = new Rectangle(dest.X, rowY, dest.Width, lh);

                bool isCursorLine = (li == this.CursorLine);
                bool inSelection = this.Marking &&
                    ((li >= this.MarkLine && li <= this.CursorLine) ||
                     (li >= this.CursorLine && li <= this.MarkLine));
                if (inSelection)
                {
                    sb.Draw(Utils.white, lineRect, NanoSel);
                }

                // line number
                string num = (li + 1).ToString().PadLeft(4, ' ');
                sb.DrawString(font, num, new Vector2(dest.X + 2, rowY + 1), NanoHelp);

                // find highlight
                int findHiStart = -1, findHiEnd = -1;
                if (this.FindActive && li == this.FindResultLine)
                {
                    findHiStart = line.IndexOf(this.FindStr, StringComparison.OrdinalIgnoreCase);
                    if (findHiStart >= 0) findHiEnd = findHiStart + this.FindStr.Length;
                }

                var text = line;
                if (text.Length > 0)
                {
                    int x = dest.X + 24;
                    for (int cIdx = 0; cIdx < text.Length; cIdx++)
                    {
                        char ch = text[cIdx];
                        string cs = ch == '\t' ? "    " : ch.ToString();
                        Color col = ch == '\t' ? NanoHelp : NanoFg;
                        if (!focused) col = NanoUnfocused;
                        if (findHiStart >= 0 && cIdx >= findHiStart && cIdx < findHiEnd)
                        {
                            sb.Draw(Utils.white, new Rectangle(x, rowY + 1, (int)font.MeasureString(cs).X + 1, lh - 2),
                                new Color(80, 120, 60));
                        }
                        sb.DrawString(font, cs, new Vector2(x, rowY + 1), col);
                        x += (int)font.MeasureString(cs).X + 1;
                        if (x > dest.Right - 30) break;
                    }
                }

                // cursor block（仅聚焦时显示）
                if (isCursorLine && focused)
                {
                    int curX = dest.X + 24;
                    for (int cIdx = 0; cIdx < this.CursorCol && cIdx < line.Length; cIdx++)
                    {
                        string cs = line[cIdx] == '\t' ? "    " : line[cIdx].ToString();
                        curX += (int)font.MeasureString(cs).X + 1;
                    }
                    if ((int)(this.os.timer * 2f) % 2 == 0)
                        sb.Draw(Utils.white, new Rectangle(curX - 1, rowY + 1, 7, lh - 2), NanoCursor);
                }
            }

            // find prompt
            if (this.FindOpen)
            {
                var promptRect = new Rectangle(dest.X, bodyBottom - lh, dest.Width, lh);
                sb.Draw(Utils.white, promptRect, Color.Black * 0.85f);
                sb.DrawString(font, "Search: " + this.FindStr + "_", new Vector2(promptRect.X + 4, promptRect.Y + 1), NanoFg);
            }

            // 底部帮助栏（GNU nano 样式，两行）
            string helpLine1 = "^G Help  ^W Whereis  ^K Cut   ^C Copy  ^Y Prev";
            string helpLine2 = "^X Exit  ^O WriteOut ^U Paste ^A Mark  ^V Next";
            var f1 = new Rectangle(dest.X, dest.Y + dest.Height - footerH, dest.Width, lh);
            var f2 = new Rectangle(dest.X, dest.Y + dest.Height - lh, dest.Width, lh);
            sb.Draw(Utils.white, f1, Color.Black);
            sb.Draw(Utils.white, f2, Color.Black);
            DrawKeyLine(sb, font, helpLine1, f1, lh);
            DrawKeyLine(sb, font, helpLine2, f2, lh);

            // ── 文件名：右下角 ──
            string name = this.FilePath;
            if (string.IsNullOrEmpty(name)) name = "New Buffer";
            if (this.Changed) name += " *";
            Vector2 nameSize = font.MeasureString(name);
            sb.Draw(Utils.white, new Rectangle(
                dest.Right - (int)nameSize.X - 8, dest.Bottom - lh, (int)nameSize.X + 6, lh), Color.Black * 0.7f);
            sb.DrawString(font, name,
                new Vector2(dest.Right - nameSize.X - 5, dest.Bottom - lh + 1),
                this.Changed ? NanoTitle : NanoHelp);

            // ── 状态消息：左下角（帮助栏上方） ──
            if (this.StatusTimer > 0f && !string.IsNullOrEmpty(this.StatusMsg))
            {
                var stRect = new Rectangle(dest.X, f1.Y - lh, dest.Width, lh);
                sb.Draw(Utils.white, stRect, Color.Black * 0.6f);
                sb.DrawString(font, this.StatusMsg, new Vector2(stRect.X + 4, stRect.Y + 1),
                    this.StatusMsg.Contains("not found") || this.StatusMsg.Contains("empty") ? NanoStatusErr : NanoStatusOk);
            }

            // 未聚焦提示
            if (!focused)
            {
                string hint = "[ click to edit ]";
                Vector2 hs = font.MeasureString(hint);
                sb.DrawString(font, hint, new Vector2(dest.X + 6, dest.Y + 2), NanoUnfocused);
            }

            // close button
            if (Button.doButton(590000002, dest.X + dest.Width - 70, dest.Y + 2, 66, 20,
                "X  [Ctrl-X]", new Color?(new Color(150, 60, 60))))
            {
                FocusManager.Clear(this.os, this);
                FocusManager.Set(this.os, null);
                this.ExitRequest = true;
            }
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
                    sb.DrawString(font, key, new Vector2(x, y), NanoHelpBold);
                    x += (int)font.MeasureString(key).X + 3;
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
