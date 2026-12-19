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
        internal int ScrollLeft = 0;
        internal int WrapCols = 80;

        private static readonly Color NanoBg = new Color(24, 24, 30);
        private static readonly Color NanoFg = new Color(220, 224, 230);
        private static readonly Color NanoTitle = new Color(120, 200, 255);
        private static readonly Color NanoHelp = new Color(150, 160, 175);
        private static readonly Color NanoHelpBold = new Color(255, 255, 255);
        private static readonly Color NanoCursor = new Color(255, 255, 255);
        private static readonly Color NanoSel = new Color(60, 90, 160);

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
            if (!this.DisplayOverrideIsActive) return;
            this.HandleKeyboard();
            if (this.ExitRequest)
            {
                this.isExiting = true;
                this.Completed();
            }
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
            bool alt = KeyDown(Keys.LeftAlt) || KeyDown(Keys.RightAlt);

            // Ctrl combos
            if (ctrl && KeyHit(Keys.S)) { SaveFile(); return; }
            if (ctrl && KeyHit(Keys.O)) { SaveFile(); return; }
            if (ctrl && KeyHit(Keys.X)) { this.ExitRequest = true; return; }
            if (ctrl && KeyHit(Keys.U)) { os.write("nano: cannot undo"); return; }
            if (ctrl && KeyHit(Keys.Z)) { if (os.write != null) os.write(string.Format("nano: saved {0}", this.FilePath)); return; }
            if (ctrl && KeyHit(Keys.W)) { this.FindOpen = true; return; }
            if (ctrl && KeyHit(Keys.G)) { if (KeyHit(Keys.Home)) {} return; }
            if (ctrl && KeyHit(Keys.K)) { if (this.Lines.Count > 1) { this.Lines.RemoveAt(this.CursorLine); if (this.CursorLine >= this.Lines.Count) this.CursorLine = this.Lines.Count - 1; this.Changed = true; } return; }
            if (ctrl && KeyHit(Keys.J)) { InsertChar('\n'); return; }
            if (ctrl && KeyHit(Keys.A)) { this.MarkLine = this.CursorLine; this.MarkCol = this.CursorCol; this.Marking = true; return; }
            if (ctrl && KeyHit(Keys.C)) { this.MarkLine = this.CursorLine; this.MarkCol = this.CursorCol; this.Marking = !this.Marking; return; }
            if (ctrl && KeyHit(Keys.Y)) { CutSelection(); return; }
            if (ctrl && KeyHit(Keys.T)) { PasteClipboard(); return; }

            // navigation
            if (KeyHit(Keys.Left)) { MoveCursor(-1, 0); return; }
            if (KeyHit(Keys.Right)) { MoveCursor(1, 0); return; }
            if (KeyHit(Keys.Up)) { MoveCursor(0, -1); return; }
            if (KeyHit(Keys.Down)) { MoveCursor(0, 1); return; }
            if (KeyHit(Keys.Home)) { this.CursorCol = 0; return; }
            if (KeyHit(Keys.End)) { this.CursorCol = this.Lines[this.CursorLine].Length; return; }
            if (KeyHit(Keys.PageUp)) { this.MovePage(-1); return; }
            if (KeyHit(Keys.PageDown)) { this.MovePage(1); return; }
            if (KeyHit(Keys.Delete)) { DeleteCursorChar(); return; }
            if (KeyHit(Keys.Back)) { Backspace(); return; }
            if (KeyHit(Keys.Tab)) { InsertChar('\t'); return; }

            char? ch = GetPrintableChar();
            if (ch != null) { InsertChar(ch.Value); return; }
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
                    case Keys.OemOpenBrackets: return '{';
                    case Keys.OemCloseBrackets: return '}';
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
            string line = this.Lines[this.CursorLine];
            if (this.CursorCol > line.Length) this.CursorCol = line.Length;
            this.Lines[this.CursorLine] = line.Substring(0, this.CursorCol) + c + line.Substring(this.CursorCol);
            this.CursorCol++;
            this.Changed = true;
            if (this.MarkLine == this.CursorLine && this.MarkCol == this.CursorCol) { this.MarkLine = -1; this.MarkCol = 0; }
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
                this.Lines.RemoveAt(this.CursorLine);
                this.CursorLine--;
                this.Lines[this.CursorLine] = prev + this.Lines[this.CursorLine];
            }
            this.Changed = true;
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
            if (this.MarkLine == this.CursorLine && this.MarkCol == this.CursorCol && !this.Marking)
            {
                // no-op
            }
        }

        private void MovePage(int dir)
        {
            int visible = Math.Max(1, this.DisplayHeight - 2);
            this.CursorLine = Math.Max(0, Math.Min(this.CursorLine + dir * visible, this.Lines.Count - 1));
            this.CursorCol = 0;
            this.EnsureVisible();
        }

        private int LineHeight => 12;

        private int DisplayHeight
        {
            get { return 20; }
        }

        private void EnsureVisible()
        {
            int rowsVisible = Math.Max(1, this.DisplayHeight - 2);
            if (this.CursorLine < this.TopLine) this.TopLine = this.CursorLine;
            if (this.CursorLine >= this.TopLine + rowsVisible) this.TopLine = this.CursorLine - rowsVisible + 1;
            if (this.TopLine < 0) this.TopLine = 0;
        }

        private void CutSelection()
        {
            int l1, c1, l2, c2;
            if (this.MarkLine <= this.CursorLine)
            {
                l1 = this.MarkLine; c1 = this.MarkCol;
                l2 = this.CursorLine; c2 = this.CursorCol;
            }
            else
            {
                l1 = this.CursorLine; c1 = this.CursorCol;
                l2 = this.MarkLine; c2 = this.MarkCol;
            }
            if (l1 == l2)
            {
                string s = this.Lines[l1];
                this.NanoClipboard = s.Substring(c1, c2 - c1);
                this.Lines[l1] = s.Substring(0, c1) + s.Substring(c2);
                this.CursorCol = c1;
                this.CursorLine = l1;
                this.Changed = true;
            }
            else
            {
                var sb = new StringBuilder();
                string first = this.Lines[l1];
                sb.Append(first.Substring(c1));
                for (int i = l1 + 1; i < l2; i++) sb.Append('\n').Append(this.Lines[i]);
                string last = this.Lines[l2];
                sb.Append('\n').Append(last.Substring(0, c2));
                this.NanoClipboard = sb.ToString();
                string merged = first.Substring(0, c1) + last.Substring(c2);
                this.Lines[l1] = merged;
                for (int i = l2; i > l1; i--) this.Lines.RemoveAt(i);
                this.CursorLine = l1;
                this.CursorCol = c1;
                this.Changed = true;
            }
            this.Marking = false;
        }

        private string NanoClipboard = "";

        private void PasteClipboard()
        {
            string clip = this.NanoClipboard;
            if (string.IsNullOrEmpty(clip)) return;
            // paste as single line, newlines become literal
            this.InsertChar(' ');
            var parts = clip.Split('\n');
            if (parts.Length == 1)
            {
                string line = this.Lines[this.CursorLine];
                int insertAt = this.CursorCol - 1;
                this.Lines[this.CursorLine] = line.Substring(0, insertAt) + parts[0] + line.Substring(insertAt);
                this.CursorCol += parts[0].Length;
            }
            else
            {
                string line = this.Lines[this.CursorLine];
                int insertAt = this.CursorCol - 1;
                string head = line.Substring(0, insertAt) + parts[0];
                string tail = line.Substring(insertAt);
                string lastPart = parts[parts.Length - 1] + tail;
                this.Lines[this.CursorLine] = head;
                for (int i = 1; i < parts.Length - 1; i++)
                {
                    this.Lines.Insert(this.CursorLine + i, parts[i]);
                }
                this.Lines.Insert(this.CursorLine + parts.Length - 1, lastPart);
                this.CursorLine += parts.Length - 1;
                this.CursorCol = parts[parts.Length - 1].Length;
            }
            this.Changed = true;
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
        }

        private void SaveFile()
        {
            if (string.IsNullOrEmpty(this.FilePath))
            {
                var osRef = this.os;
                if (Fs.ResolveDir(osRef, "") == null) return;
                this.FilePath = "untitled";
            }
            var sb = new StringBuilder();
            for (int i = 0; i < this.Lines.Count; i++)
            {
                sb.Append(this.Lines[i]);
                if (i < this.Lines.Count - 1) sb.Append('\n');
            }
            string data = sb.ToString();
            var osRef2 = this.os;
            Folder dirRef = Fs.ResolveDir(osRef2, "");
            if (dirRef == null) return;
            var fe = Fs.ResolveFile(osRef2, this.FilePath, out _);
            if (fe != null)
            {
                fe.data = data;
            }
            else
            {
                dirRef.files.Add(new FileEntry(data, Fs.BaseName(this.FilePath)));
            }
            this.Changed = false;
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

            int lh = this.LineHeight;
            int headerH = lh * 1;
            int footerH = lh * 2;
            int bodyTop = dest.Y + headerH;
            int bodyBottom = dest.Y + dest.Height - footerH;
            int bodyH = bodyBottom - bodyTop;
            int rowsVisible = Math.Max(1, bodyH / lh);

            var font = GuiData.tinyfont ?? GuiData.detailfont;

            // background
            sb.Draw(Utils.white, dest, NanoBg);
            var body = new Rectangle(dest.X, bodyTop, dest.Width, bodyH);
            sb.Draw(Utils.white, body, new Color(12, 12, 16));

            // header: filename + modified
            string header = this.FilePath;
            if (string.IsNullOrEmpty(header)) header = "[ No filename ]";
            if (this.Changed) header += " *";
            DrawWrappedText(sb, font, header, dest.X + 6, bodyTop + 2, dest.Width - 10, NanoTitle, lh);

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
                bool inSelection = false;
                if (this.MarkLine > 0 || (this.MarkLine == 0 && this.MarkCol > 0))
                {
                    int l1 = Math.Min(this.MarkLine, li);
                    int l2 = Math.Max(this.MarkLine, li);
                    if (li >= l1 && li <= l2) inSelection = true;
                }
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
                    int x = dest.X + 20;
                    for (int cIdx = 0; cIdx < text.Length; cIdx++)
                    {
                        char ch = text[cIdx];
                        Color col = NanoFg;
                        if (ch == '\t') col = NanoHelp;
                        // find highlight band
                        if (findHiStart >= 0 && cIdx >= findHiStart && cIdx < findHiEnd)
                        {
                            sb.Draw(Utils.white, new Rectangle(x, rowY + 1, (int)font.MeasureString(ch.ToString()).X + 1, lh - 2),
                                new Color(80, 120, 60));
                        }
                        sb.DrawString(font, ch.ToString(), new Vector2(x, rowY + 1), col);
                        x += (int)font.MeasureString(ch.ToString()).X + 1;
                    }
                }

                // cursor block
                if (isCursorLine)
                {
                    int curX = dest.X + 20;
                    for (int cIdx = 0; cIdx < this.CursorCol && cIdx < line.Length; cIdx++)
                    {
                        curX += (int)font.MeasureString(line[cIdx].ToString()).X + 1;
                    }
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
            else if (this.FindActive && this.FindResultLine < 0)
            {
                var promptRect = new Rectangle(dest.X, bodyBottom - lh, dest.Width, lh);
                sb.Draw(Utils.white, promptRect, Color.Black * 0.6f);
                sb.DrawString(font, "No matches", new Vector2(promptRect.X + 4, promptRect.Y + 1), new Color(220, 80, 80));
            }

            // footer: help bar (GNU nano style)
            string helpLine1 = string.Format("^G Help   ^W Whereis   ^K Cut    ^C Copy");
            string helpLine2 = string.Format("^X Exit   ^O Write    ^V Paste  ^A Mark");
            var f1 = new Rectangle(dest.X, bodyBottom, dest.Width, lh);
            var f2 = new Rectangle(dest.X, bodyBottom + lh, dest.Width, lh);
            sb.Draw(Utils.white, f1, Color.Black);
            sb.Draw(Utils.white, f2, Color.Black);
            DrawKeyLine(sb, font, helpLine1, f1, lh);
            DrawKeyLine(sb, font, helpLine2, f2, lh);

            // close button
            if (Button.doButton(590000002, dest.X + dest.Width - 70, dest.Y + 2, 66, 20,
                "X  [Ctrl-X]", new Color?(new Color(150, 60, 60))))
            {
                this.ExitRequest = true;
            }
        }

        private static void DrawWrappedText(SpriteBatch sb, SpriteFont font, string text, int x, int y, int maxW, Color color, int lh)
        {
            if (string.IsNullOrEmpty(text)) return;
            // simple: draw as-is, clip
            sb.DrawString(font, text, new Vector2(x, y), color);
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
                    x += (int)font.MeasureString(key).X + 4;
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

            os.delayer.Post(ActionDelayer.NextTick(), delegate { os.addExe(nano); });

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
