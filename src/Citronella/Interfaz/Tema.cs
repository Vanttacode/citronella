using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Citronella.Interfaz
{
    static class Tema
    {
        public static readonly Color Fondo = Color.FromArgb(5, 10, 8), Lateral = Color.Black, Panel = Color.FromArgb(13, 22, 18), Borde = Color.FromArgb(34, 54, 45),
            Texto = Color.FromArgb(234, 244, 238), Suave = Color.FromArgb(150, 173, 162), Verde = Color.FromArgb(139, 209, 63), Celeste = Color.FromArgb(79, 209, 232),
            Ambar = Color.FromArgb(242, 169, 59), Rojo = Color.FromArgb(255, 120, 106), Seleccion = Color.FromArgb(24, 44, 34);

        public static Font Letra(float t, bool fuerte = false) => new Font(fuerte ? "Segoe UI Semibold" : "Segoe UI", t);

        public static Label Etiqueta(string texto, float t = 9.75f, Color? c = null, bool fuerte = false) =>
            new Label { Text = texto, AutoSize = true, Font = Letra(t, fuerte), ForeColor = c ?? Texto, Margin = new Padding(0, 0, 0, 6), UseMnemonic = false };

        public static Button Boton(string texto, EventHandler clic, bool principal = false)
        {
            var b = new Boton { Text = texto, Principal = principal, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 6, 12, 6), Margin = new Padding(0, 0, 8, 8), Font = Letra(9.75f, principal), FlatStyle = FlatStyle.Flat, UseMnemonic = false };
            b.Click += clic; b.Pintar();
            return b;
        }

        public static CheckBox Casilla(string texto, bool marcada) =>
            new CheckBox { Text = texto, Checked = marcada, AutoSize = true, ForeColor = Texto, Margin = new Padding(0, 6, 18, 6), UseMnemonic = false };

        public static DataGridView Tabla()
        {
            var t = new TablaSuave
            {
                Dock = DockStyle.Fill, BackgroundColor = Panel, GridColor = Borde, BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                EnableHeadersVisualStyles = false, ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None, RowHeadersVisible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None
            };
            t.DefaultCellStyle = new DataGridViewCellStyle { Font = Letra(9.75f), BackColor = Panel, ForeColor = Texto, SelectionBackColor = Seleccion, SelectionForeColor = Texto, Padding = new Padding(6, 0, 6, 0) };
            t.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { Font = Letra(9), BackColor = Panel, ForeColor = Suave, SelectionBackColor = Panel, SelectionForeColor = Suave, Padding = new Padding(6, 6, 6, 6), Alignment = DataGridViewContentAlignment.MiddleLeft };
            return t;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int t);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);

        /// <summary>Barra de título y de desplazamiento oscuras, donde Windows las soporta.</summary>
        public static void Oscurecer(Form f)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            try { int si = 1; DwmSetWindowAttribute(f.Handle, 20, ref si, 4); Barras(f); }
            catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { } // WinPE no trae estas DLL
        }
        static void Barras(Control c)
        {
            if (c is ScrollBar || c is TextBox) SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
            foreach (Control h in c.Controls) Barras(h);
        }
    }

    sealed class TablaSuave : DataGridView { public TablaSuave() { DoubleBuffered = true; } }

    sealed class Boton : Button
    {
        public bool Principal;
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Pintar(); }
        public void Pintar()
        {
            bool lleno = Principal && Enabled;
            BackColor = lleno ? Tema.Verde : Tema.Panel; ForeColor = lleno ? Color.Black : Tema.Texto;
            FlatAppearance.BorderColor = lleno ? Tema.Verde : Tema.Borde; FlatAppearance.BorderSize = 1;
            FlatAppearance.MouseOverBackColor = lleno ? Color.FromArgb(160, 226, 88) : Tema.Seleccion; FlatAppearance.MouseDownBackColor = lleno ? Color.FromArgb(120, 184, 50) : Tema.Borde;
        }
    }
}
