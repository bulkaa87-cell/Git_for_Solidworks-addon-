// The window that asks for the name in the versions when git has none (the first Save Version on a computer).
using System;
using System.Drawing;
using System.Windows.Forms;

namespace SolidWorksGit
{
    public sealed class IdentityForm : ThemedForm
    {
        readonly TextBox nameBox = new TextBox();
        readonly TextBox emailBox = new TextBox();
        readonly Label emailHint = new Label { Tag = "gray", AutoSize = false };
        readonly Label error = new Label { Tag = "keep" };

        public string AuthorName { get { return nameBox.Text.Trim(); } }

        /// <summary>The typed address, or the local address if the box is empty.</summary>
        public string AuthorEmail
        {
            get
            {
                string e = emailBox.Text.Trim();
                return e.Length > 0 ? e : GitIdentity.LocalEmail(AuthorName);
            }
        }

        public IdentityForm(string name, string email)
        {
            Text = "Your Name for the Versions";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            int x = Dpi.S(12), lw = Dpi.S(118), ix = Dpi.S(136), iw = Dpi.S(352), y = Dpi.S(12);
            Controls.Add(new Label
            {
                Text = "Git writes a name into each version. Type the name that you want to see in the history.\n\n" +
                       "No account and no online registration are necessary. The versions stay on this computer.",
                Left = x, Top = y, Width = Dpi.S(476), Height = Dpi.S(66),
            });
            y += Dpi.S(72);
            Controls.Add(new Label { Text = "Name:", Left = x, Top = y + Dpi.S(3), Width = lw, Height = Dpi.S(20) });
            nameBox.SetBounds(ix, y, iw, Dpi.S(24));
            nameBox.Text = name ?? "";
            nameBox.MaxLength = 100;
            Controls.Add(nameBox);
            y += Dpi.S(32);
            Controls.Add(new Label { Text = "E-mail (optional):", Left = x, Top = y + Dpi.S(3), Width = lw, Height = Dpi.S(20) });
            emailBox.SetBounds(ix, y, iw, Dpi.S(24));
            emailBox.Text = email ?? "";
            emailBox.MaxLength = 100;
            Controls.Add(emailBox);
            y += Dpi.S(28);
            emailHint.SetBounds(ix, y, iw, Dpi.S(52));
            Controls.Add(emailHint);
            y += Dpi.S(54);
            error.SetBounds(x, y, Dpi.S(476), Dpi.S(20));
            error.ForeColor = Color.FromArgb(220, 60, 50);
            Controls.Add(error);
            y += Dpi.S(24);

            var ok = new Button { Text = "OK" };
            ok.SetBounds(Dpi.S(312), y, Dpi.S(84), Dpi.S(28));
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(Dpi.S(404), y, Dpi.S(84), Dpi.S(28));
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
            ClientSize = new Size(Dpi.S(500), y + Dpi.S(40));

            ok.Click += (s, e) =>
            {
                if (AuthorName.Length == 0)
                {
                    error.Text = "Type a name.";
                    nameBox.Focus();
                    return;
                }
                string bad = emailBox.Text.Trim().Length > 0 ? GitIdentity.CheckEmail(emailBox.Text) : null;
                if (bad != null)
                {
                    error.Text = bad;
                    emailBox.Focus();
                    return;
                }
                DialogResult = DialogResult.OK;
            };
            nameBox.TextChanged += (s, e) => { error.Text = ""; ShowHint(); };
            emailBox.TextChanged += (s, e) => error.Text = "";
            Shown += (s, e) => { nameBox.Focus(); nameBox.SelectAll(); };
            ShowHint();
        }

        void ShowHint()
        {
            emailHint.Text = "Empty: the add-in uses " + GitIdentity.LocalEmail(AuthorName) + ". Type a real address only if you send " +
                             "the versions to GitHub or a similar server.";
        }
    }
}
