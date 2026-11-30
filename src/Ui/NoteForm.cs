// The small window of "Save Version with Note".
using System;
using System.Drawing;
using System.Windows.Forms;

namespace SolidWorksGit
{
    public sealed class NoteForm : ThemedForm
    {
        readonly TextBox box = new TextBox();

        public string Note { get { return box.Text.Trim(); } }

        public NoteForm(string fileName)
        {
            float k;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = Math.Max(1f, g.DpiX / 96f);
            Func<float, int> S = v => (int)Math.Round(v * k);

            Text = "Save Version with Note";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(S(460), S(136));

            var label = new Label
            {
                Text = "Note for this version of " + fileName + "\n(for example: \"add the stringers\"):",
                AutoEllipsis = true,
                Left = S(12), Top = S(10), Width = S(436), Height = S(36),
            };
            box.SetBounds(S(12), S(52), S(436), S(24));
            box.MaxLength = 200;

            var ok = new Button { Text = "Save Version", DialogResult = DialogResult.OK };
            ok.SetBounds(S(242), S(94), S(110), S(28));
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(S(360), S(94), S(88), S(28));

            Controls.AddRange(new Control[] { label, box, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
            Shown += (s, e) => box.Focus();
        }
    }
}
