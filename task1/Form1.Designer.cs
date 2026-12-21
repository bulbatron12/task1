using System.Drawing;
using System.Windows.Forms;

namespace task1
{
    partial class Form1
    {
        private void InitializeComponent()
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1120, 746);
            MinimumSize = new Size(930, 650);
            Font = new Font("Segoe UI", 10F);
            StartPosition = FormStartPosition.CenterScreen;
            Text = "Чудо Обувь";
            ResumeLayout(false);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                foreach (var image in images.Values)
                    image?.Dispose();
            }
        }
    }
}
