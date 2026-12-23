using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Citronella.Nucleo;

namespace Citronella.Interfaz
{
    public sealed class Ventana : Form
    {
        readonly IEquipo _equipo; readonly string _base; readonly Registro _registro; readonly Biblioteca _biblioteca; readonly Instalador _instalador;
        SistemaInfo _sistema = new SistemaInfo(); List<Evaluacion> _evaluaciones = new List<Evaluacion>();
        CancellationTokenSource _cancelar; bool _ocupada;

        readonly Panel _contenido = new Panel { Dock = DockStyle.Fill };
        readonly List<Button> _menu = new List<Button>(); readonly List<Control> _paginas = new List<Control>(); readonly List<Control> _bloqueables = new List<Control>();
        readonly Label _maquina = Tema.Etiqueta("Leyendo el equipo...", 10.5f, null, true), _detalleMaquina = Tema.Etiqueta(" ", 9, Tema.Suave);
        readonly Label _titular = Tema.Etiqueta("Buscando dispositivos...", 18, null, true), _subtitulo = Tema.Etiqueta(" ", 9.75f, Tema.Suave);
        readonly DataGridView _tabla = Tema.Tabla(), _respaldos = Tema.Tabla();
        readonly CheckBox _todo = Tema.Casilla("Mostrar todos los dispositivos", false), _respaldar = Tema.Casilla("Respaldar los drivers actuales antes", true), _punto = Tema.Casilla("Crear punto de restauración", true);
        readonly Button _instalar; readonly Label _resumenBiblioteca = Tema.Etiqueta(" ", 9.75f, Tema.Suave), _pendientes = Tema.Etiqueta(" ", 9.75f, Tema.Suave);
        readonly Button _bajarPendientes; readonly List<CheckBox> _categorias = new List<CheckBox>();
        readonly TextBox _bitacora = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Tema.Panel, ForeColor = Tema.Texto, BorderStyle = BorderStyle.None };
        readonly Label _estado = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Tema.Suave, AutoEllipsis = true, UseMnemonic = false };
        readonly Panel _barra = new Panel { Dock = DockStyle.Top, Height = 3, BackColor = Tema.Borde }, _avance = new Panel { Dock = DockStyle.Left, Width = 0, BackColor = Tema.Verde };
        readonly Button _botonCancelar;

        public Ventana(IEquipo equipo, string carpetaBase)
        {
            _equipo = equipo; _base = carpetaBase; _registro = new Registro(carpetaBase); _biblioteca = new Biblioteca(carpetaBase); _instalador = new Instalador(equipo, _registro, carpetaBase);
            Text = "Citronella"; Font = Tema.Letra(9.75f); BackColor = Tema.Fondo; ForeColor = Tema.Texto; StartPosition = FormStartPosition.CenterScreen;
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(1140, 720); MinimumSize = new Size(960, 620);
            using (var i = Recurso("citronella.ico")) Icon = new Icon(i);

            _instalar = Tema.Boton("Instalar", async (s, e) => await Instalar(), true);
            _bajarPendientes = Tema.Boton("Descargar pendientes", async (s, e) => await DescargarPendientes());
            _botonCancelar = Tema.Boton("Cancelar", (s, e) => { _cancelar?.Cancel(); Estado("Cancelando al terminar el paso actual..."); });
            _botonCancelar.Visible = false; _botonCancelar.Dock = DockStyle.Right; _botonCancelar.Padding = new Padding(8, 0, 8, 0);

            var pie = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(24, 0, 16, 0), BackColor = Tema.Lateral };
            var fila = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 4) }; fila.Controls.Add(_estado); fila.Controls.Add(_botonCancelar);
            _barra.Controls.Add(_avance); pie.Controls.Add(fila); pie.Controls.Add(_barra);

            _paginas.AddRange(new[] { PaginaDrivers(), PaginaBiblioteca(), PaginaRespaldos(), PaginaRegistro() });
            foreach (var p in _paginas) { p.Dock = DockStyle.Fill; p.Visible = false; _contenido.Controls.Add(p); }
            _contenido.Padding = new Padding(28, 22, 24, 12);
            Controls.Add(_contenido); Controls.Add(pie); Controls.Add(Lateral());
            _registro.Linea += l => { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => _bitacora.AppendText(l + Environment.NewLine))); };
            Mostrar(0);
        }

        static Stream Recurso(string n) => typeof(Ventana).Assembly.GetManifestResourceStream(n);

        Control Lateral()
        {
            var p = new Panel { Dock = DockStyle.Left, Width = 216, BackColor = Tema.Lateral };
            var nombres = new[] { "Drivers", "Biblioteca", "Respaldos", "Registro" };
            for (int i = nombres.Length - 1; i >= 0; i--)
            {
                int n = i;
                var b = new Button { Text = nombres[i], Dock = DockStyle.Top, Height = 44, FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(24, 0, 0, 0), Font = Tema.Letra(10.5f) };
                b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = Tema.Seleccion; b.Click += (s, e) => Mostrar(n);
                _menu.Insert(0, b); p.Controls.Add(b);
            }
            var logo = new PictureBox { Dock = DockStyle.Top, Height = 216, SizeMode = PictureBoxSizeMode.Zoom, Padding = new Padding(8), Image = Image.FromStream(Recurso("logo.png")), AccessibleName = "Citronella" };
            p.Controls.Add(logo);
            p.Controls.Add(new Label { Dock = DockStyle.Bottom, Height = 34, Text = "Versión " + Application.ProductVersion.Split('+')[0], ForeColor = Tema.Suave, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(24, 0, 0, 8) });
            return p;
        }

        public void Mostrar(int n)
        {
            for (int i = 0; i < _paginas.Count; i++)
            {
                _paginas[i].Visible = i == n;
                _menu[i].BackColor = i == n ? Tema.Seleccion : Tema.Lateral; _menu[i].ForeColor = i == n ? Tema.Verde : Tema.Texto;
            }
            if (n == 1) RefrescarBiblioteca();
            if (n == 2) RefrescarRespaldos();
        }

        static TableLayoutPanel Pagina(params object[] filas)
        {
            var t = new TableLayoutPanel { ColumnCount = 1, RowCount = filas.Length };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < filas.Length; i++)
            {
                var c = (Control)filas[i];
                bool crece = c is DataGridView || c is TextBox;
                t.RowStyles.Add(crece ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
                if (crece) c.Margin = new Padding(0, 8, 0, 10);
                t.Controls.Add(c, 0, i);
            }
            return t;
        }

        FlowLayoutPanel Fila(params Control[] c)
        {
            var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4) };
            f.Controls.AddRange(c); _bloqueables.AddRange(c.Where(x => x is ButtonBase));
            return f;
        }

        Control PaginaDrivers()
        {
            var marca = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 5, MinimumWidth = 36, FlatStyle = FlatStyle.Flat };
            _tabla.Columns.Add(marca);
            foreach (var c in new[] { Tuple.Create("Dispositivo", 38), Tuple.Create("Estado", 17), Tuple.Create("Driver actual", 18), Tuple.Create("Driver en el pendrive", 24) })
                _tabla.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = c.Item1, FillWeight = c.Item2, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
            _tabla.CurrentCellDirtyStateChanged += (s, e) => { if (_tabla.IsCurrentCellDirty) _tabla.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            _tabla.CellValueChanged += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 0) ContarElegidos(); };
            _todo.CheckedChanged += (s, e) => LlenarTabla();
            _maquina.Margin = new Padding(0);
            _detalleMaquina.Margin = new Padding(0, 0, 0, 14);
            _titular.Margin = new Padding(0);
            return Pagina(_maquina, _detalleMaquina, _titular, _subtitulo, _tabla, Fila(_todo, _respaldar, _punto),
                Fila(_instalar, Tema.Boton("Volver a escanear", async (s, e) => await Escanear())));
        }

        Control PaginaBiblioteca()
        {
            Func<string, Label> titulo = t => { var l = Tema.Etiqueta(t, 11.5f, null, true); l.Margin = new Padding(0, 14, 0, 2); return l; };
            Func<string, Label> texto = t => { var l = Tema.Etiqueta(t, 9.75f, Tema.Suave); l.MaximumSize = new Size(780, 0); return l; };
            foreach (var c in Descargador.IdsComunes(_base).Select(i => i.Categoria).Distinct()) _categorias.Add(Tema.Casilla(c, c != "Video"));
            var p = Pagina(Tema.Etiqueta("Biblioteca del pendrive", 18, null, true), _resumenBiblioteca,
                titulo("Biblioteca base"),
                texto("Descarga desde el catálogo oficial de Microsoft los drivers más recientes para el hardware más común, en Windows 10 y 11 de 64 bits. Requiere internet y puede tardar varios minutos. Audio y video cambian según la marca del equipo; video ocupa decenas de GB."),
                Fila(_categorias.ToArray()), Fila(Tema.Boton("Descargar o actualizar", async (s, e) => await DescargarBase(), true)),
                titulo("Hardware pendiente"), _pendientes,
                Fila(_bajarPendientes, Tema.Boton("Buscar para este equipo", async (s, e) => await DescargarEsteEquipo())),
                titulo("Drivers que ya tienes"), texto("Carpetas, .zip o .cab con archivos .inf, por ejemplo los paquetes por modelo de Dell, HP o Lenovo ya extraídos."),
                Fila(Tema.Boton("Agregar carpeta", async (s, e) => await ImportarCarpeta()), Tema.Boton("Agregar .zip o .cab", async (s, e) => await ImportarArchivo()), Tema.Boton("Abrir biblioteca", (s, e) => Abrir("Drivers"))));
            p.AutoScroll = true;
            return p;
        }

        Control PaginaRespaldos()
        {
            foreach (var c in new[] { Tuple.Create("Equipo", 50), Tuple.Create("Fecha", 25), Tuple.Create("Drivers", 15) })
                _respaldos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = c.Item1, FillWeight = c.Item2, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
            return Pagina(Tema.Etiqueta("Respaldos de drivers", 18, null, true), Tema.Etiqueta("Haz un respaldo antes de formatear y restáuralo después, sin internet.", 9.75f, Tema.Suave), _respaldos,
                Fila(Tema.Boton("Respaldar este equipo", async (s, e) => await Respaldar(), true), Tema.Boton("Restaurar el seleccionado", async (s, e) => await Restaurar()), Tema.Boton("Abrir carpeta", (s, e) => Abrir("Respaldos"))));
        }

        Control PaginaRegistro() => Pagina(Tema.Etiqueta("Registro", 18, null, true), Tema.Etiqueta("Todo lo que hizo Citronella queda guardado en la carpeta Registros.", 9.75f, Tema.Suave), _bitacora, Fila(Tema.Boton("Abrir carpeta", (s, e) => Abrir("Registros"))));

        protected override async void OnShown(EventArgs e) { base.OnShown(e); Tema.Oscurecer(this); await Escanear(); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_ocupada && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Avisar("Hay un trabajo en curso. Cancélalo o espera a que termine antes de cerrar o retirar el pendrive."); }
            base.OnFormClosing(e);
        }

        // ---------- Acciones ----------

        /// <summary>Toda tarea pasa por aquí: una a la vez, con avance, cancelación y errores visibles.</summary>
        async Task<bool> Trabajar(string inicio, Func<Action<string, int, int>, CancellationToken, Task> tarea)
        {
            if (_ocupada) return false;
            _ocupada = true; _cancelar = new CancellationTokenSource(); Bloquear(true); Avance(inicio, 0, 1);
            var final = "Listo";
            try
            {
                var ct = _cancelar.Token;
                await Task.Run(() => tarea((t, i, n) => BeginInvoke((Action)(() => Avance(t, i, n))), ct));
                return true;
            }
            catch (OperationCanceledException) { final = "Cancelado"; return false; }
            catch (Exception ex) { _registro.Escribir("ERROR " + ex); final = "Error: " + ex.Message; Avisar(ex.Message, MessageBoxIcon.Error); return false; }
            finally { _ocupada = false; _cancelar.Dispose(); _cancelar = null; Bloquear(false); Avance(final, 0, 1); ContarElegidos(); }
        }

        async Task Escanear()
        {
            _titular.Text = "Buscando dispositivos..."; _subtitulo.Text = " ";
            SistemaInfo s = null; List<Evaluacion> ev = null;
            bool bien = await Trabajar("Leyendo la biblioteca", (p, ct) =>
            {
                _biblioteca.Actualizar(t => p(t, 0, 1), ct);
                p("Leyendo el hardware", 1, 2);
                s = _equipo.LeerSistema();
                ev = _equipo.LeerDispositivos().Select(d => Evaluador.Evaluar(d, s, _biblioteca)).OrderBy(e => e.Estado).ThenByDescending(e => e.Mejor != null).ThenBy(e => e.Dispositivo.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
                foreach (var a in _biblioteca.Avisos) _registro.Escribir("Aviso: " + a);
                try { Pendiente.Guardar(_base, s, ev.Where(e => e.TieneProblema && e.Mejor == null).Select(e => e.Dispositivo)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _registro.Escribir("No se pudo anotar el hardware pendiente: " + ex.Message); }
                return Task.FromResult(0);
            });
            if (!bien) { _titular.Text = "No se pudo completar el escaneo"; _subtitulo.Text = "Revisa el registro y vuelve a intentarlo."; return; }
            _sistema = s; _evaluaciones = ev;
            _maquina.Text = s.Titulo.Length > 0 ? s.Titulo : "Equipo sin identificar";
            _detalleMaquina.Text = string.Join("   ·   ", new[] { s.NombreWindows + " (" + s.Version.Build + ")", s.Procesador, s.Serie.Length > 0 ? "Serie " + s.Serie : "" }.Where(x => x.Length > 0));
            _registro.Escribir("Escaneo de " + s.Titulo + ": " + ev.Count + " dispositivos, " + ev.Count(e => e.TieneProblema) + " con problemas, " + _biblioteca.Paquetes.Count + " drivers en la biblioteca");
            LlenarTabla(); RefrescarBiblioteca();
        }

        void LlenarTabla()
        {
            int mal = _evaluaciones.Count(e => e.TieneProblema), arreglables = _evaluaciones.Count(e => e.TieneProblema && e.Mejor != null), nuevos = _evaluaciones.Count(e => e.Estado == Nucleo.Estado.Actualizable);
            _titular.Text = mal == 0 ? "Todos los dispositivos tienen driver" : Plural(mal, "dispositivo necesita driver", "dispositivos necesitan driver");
            _titular.ForeColor = mal == 0 ? Tema.Verde : Tema.Texto;
            var partes = new List<string>();
            if (mal > 0) partes.Add(arreglables == mal ? "El pendrive tiene solución para todos." : arreglables == 0 ? "El pendrive aún no tiene esos drivers. Quedaron anotados en Biblioteca para descargarlos con internet." : "El pendrive tiene " + arreglables + "; el resto quedó anotado en Biblioteca para descargarlo con internet.");
            if (nuevos > 0) partes.Add("Hay " + Plural(nuevos, "actualización opcional.", "actualizaciones opcionales."));
            _subtitulo.Text = partes.Count > 0 ? string.Join(" ", partes) : " ";

            _tabla.Rows.Clear();
            foreach (var e in _evaluaciones.Where(e => _todo.Checked || e.TieneProblema || e.Estado != Nucleo.Estado.Correcto))
            {
                var d = e.Dispositivo;
                // Las actualizaciones no se marcan solas: si algo funciona, lo decide el técnico.
                int i = _tabla.Rows.Add(e.TieneProblema && e.Instalable, d.Nombre, TextoEstado(e), d.VersionActual.Length > 0 ? d.VersionActual + Fecha(d.FechaActual) : "—", e.Instalable ? e.Mejor.Paquete.Version + Fecha(e.Mejor.Paquete.Fecha) : "—");
                var r = _tabla.Rows[i]; r.Tag = e; r.Height = Font.Height + 14; r.Cells[0].ReadOnly = !e.Instalable;
                r.Cells[2].Style.ForeColor = r.Cells[2].Style.SelectionForeColor = e.Estado == Nucleo.Estado.Correcto ? Tema.Suave : e.Estado == Nucleo.Estado.Actualizable ? Tema.Celeste : e.TieneProblema ? Tema.Rojo : Tema.Ambar;
                r.Cells[1].ToolTipText = string.Join(Environment.NewLine, d.HardwareIds.Take(3));
                if (e.Mejor != null) r.Cells[4].ToolTipText = e.Mejor.Descripcion + Environment.NewLine + e.Mejor.Paquete.Proveedor + Environment.NewLine + e.Mejor.Paquete.Ruta;
            }
            _tabla.ClearSelection(); ContarElegidos();
        }

        static string TextoEstado(Evaluacion e)
        {
            switch (e.Estado)
            {
                case Nucleo.Estado.FaltaDriver: return "Sin driver";
                case Nucleo.Estado.ConError: return "Error " + e.Dispositivo.CodigoError;
                case Nucleo.Estado.Generico: return "Driver genérico";
                case Nucleo.Estado.Actualizable: return "Hay uno más nuevo";
                case Nucleo.Estado.Deshabilitado: return "Deshabilitado";
                case Nucleo.Estado.ReinicioPendiente: return "Falta reiniciar";
                default: return "Correcto";
            }
        }

        static string Fecha(DateTime? f) => f.HasValue && f.Value.Year > 1990 ? "  (" + f.Value.ToString("MM/yyyy") + ")" : "";
        static string Plural(int n, string uno, string varios) => n + " " + (n == 1 ? uno : varios);

        List<Evaluacion> Elegidos() => _tabla.Rows.Cast<DataGridViewRow>().Where(r => Equals(r.Cells[0].Value, true) && r.Tag is Evaluacion e && e.Instalable).Select(r => (Evaluacion)r.Tag).ToList();
        void ContarElegidos() { int n = Elegidos().Count; _instalar.Text = n == 0 ? "Instalar drivers" : "Instalar " + Plural(n, "driver", "drivers"); _instalar.Enabled = n > 0 && !_ocupada; }

        async Task Instalar()
        {
            var elegidos = Elegidos(); if (elegidos.Count == 0) return;
            bool respaldar = _respaldar.Checked, punto = _punto.Checked, sinPunto = false; Informe informe = null;
            bool bien = await Trabajar("Preparando", (p, ct) =>
            {
                if (punto) { p("Creando punto de restauración", 0, 1); sinPunto = !_instalador.PuntoDeRestauracion(); }
                ct.ThrowIfCancellationRequested();
                if (respaldar) { p("Respaldando los drivers actuales", 0, 1); _instalador.Respaldar(_sistema); }
                ct.ThrowIfCancellationRequested();
                informe = _instalador.Instalar(elegidos, _sistema, _biblioteca, p, ct);
                return Task.FromResult(0);
            });
            if (!bien) return;
            var l = new List<string>();
            int ok = informe.Cuantos(Resultado.Instalado), re = informe.Cuantos(Resultado.NecesitaReinicio), ig = informe.Cuantos(Resultado.SinCambios);
            if (ok > 0) l.Add(Plural(ok, "driver instalado.", "drivers instalados."));
            if (re > 0) l.Add(Plural(re, "driver se completa al reiniciar.", "drivers se completan al reiniciar."));
            if (ig > 0) l.Add(ig + " sin cambios.");
            var fallos = informe.Dispositivos.Where(d => d.Resultado == Resultado.Fallo).ToList();
            if (fallos.Count > 0) l.Add(Environment.NewLine + "No se pudo con " + fallos.Count + ":" + Environment.NewLine + string.Join(Environment.NewLine, fallos.Take(6).Select(f => "• " + f.Dispositivo + ": " + f.Detalle)));
            if (sinPunto) l.Add(Environment.NewLine + "Windows no creó el punto de restauración: lo tiene desactivado o ya hizo uno en las últimas 24 horas.");
            if (informe.Reiniciar || re > 0) l.Add(Environment.NewLine + "Reinicia el equipo para terminar.");
            Avisar(string.Join(Environment.NewLine, l), fallos.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            await Escanear();
        }

        async Task Respaldar()
        {
            string carpeta = null;
            if (!await Trabajar("Respaldando los drivers de este equipo", (p, ct) => { carpeta = _instalador.Respaldar(_sistema); return Task.FromResult(0); })) return;
            RefrescarRespaldos();
            Avisar(carpeta == null ? "Este equipo solo usa drivers incluidos en Windows. No hay nada que respaldar." : "Respaldo guardado en:" + Environment.NewLine + carpeta);
        }

        async Task Restaurar()
        {
            if (_respaldos.SelectedRows.Count == 0) { Avisar("Selecciona un respaldo de la lista."); return; }
            var carpeta = (string)_respaldos.SelectedRows[0].Tag;
            bool propio = Path.GetFileName(carpeta).StartsWith(Instalador.NombreRespaldo(_sistema) + "_", StringComparison.OrdinalIgnoreCase);
            if (MessageBox.Show(this, (propio ? "" : "Este respaldo es de otro equipo. ") + "¿Restaurar estos drivers en este equipo?", "Citronella", MessageBoxButtons.YesNo, propio ? MessageBoxIcon.Question : MessageBoxIcon.Warning, propio ? MessageBoxDefaultButton.Button1 : MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            bool reiniciar = false;
            if (!await Trabajar("Restaurando drivers", (p, ct) => { reiniciar = _instalador.Restaurar(carpeta); return Task.FromResult(0); })) return;
            Avisar("Drivers restaurados." + (reiniciar ? " Reinicia el equipo para terminar." : ""));
            await Escanear();
        }

        Task DescargarBase()
        {
            var cat = new HashSet<string>(_categorias.Where(c => c.Checked).Select(c => c.Text));
            if (cat.Count == 0) { Avisar("Marca al menos una categoría."); return Task.FromResult(0); }
            return Descargar((d, p, ct) => d.Base(Descargador.IdsComunes(_base).Where(i => cat.Contains(i.Categoria)), p, ct));
        }

        Task DescargarEsteEquipo() => Descargar((d, p, ct) => d.Para(_evaluaciones.Where(e => e.TieneProblema && e.Mejor == null).Concat(_evaluaciones.Where(e => e.Mejor != null || e.Dispositivo.InfActual.StartsWith("oem", StringComparison.OrdinalIgnoreCase)))
            .Select(e => e.Dispositivo).Where(x => CatalogoMicrosoft.Consultas(x).Count > 0).ToList(), _sistema, p, ct));

        Task DescargarPendientes() => Descargar(async (d, p, ct) =>
        {
            var total = new InformeDescarga();
            foreach (var x in Pendiente.Leer(_base))
            {
                var r = await d.Para(x.Dispositivos, x.Sistema, p, ct).ConfigureAwait(false);
                total.Descargados += r.Descargados; total.YaEstaban += r.YaEstaban; total.Errores.AddRange(r.Errores); total.SinDriver.AddRange(r.SinDriver);
            }
            return total;
        });

        async Task Descargar(Func<Descargador, Action<string, int, int>, CancellationToken, Task<InformeDescarga>> tarea)
        {
            InformeDescarga r = null;
            bool bien = await Trabajar("Conectando con el catálogo de Microsoft", async (p, ct) =>
            {
                using (var c = new CatalogoMicrosoft(Path.Combine(_base, "Drivers"))) r = await tarea(new Descargador(c, _registro), p, ct).ConfigureAwait(false);
            });
            // Aunque se cancele, lo ya descargado sirve: el escaneo lo incorpora y limpia los pendientes resueltos.
            await Escanear();
            await LimpiarPendientes();
            if (!bien) return;
            var t = Plural(r.Descargados, "driver nuevo", "drivers nuevos") + " en la biblioteca. " + r.YaEstaban + " ya estaban al día.";
            if (r.SinDriver.Count > 0) t += Environment.NewLine + r.SinDriver.Count + " sin driver en el catálogo de Microsoft (la lista está en el registro).";
            if (r.Errores.Count > 0) t += Environment.NewLine + r.Errores.Count + " con error de descarga. Vuelve a intentarlo para completarlos.";
            Avisar(t, r.Errores.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        Task LimpiarPendientes()
        {
            try { Pendiente.Depurar(_base, _biblioteca); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _registro.Escribir("No se pudieron actualizar los pendientes: " + ex.Message); }
            RefrescarBiblioteca();
            return Task.FromResult(0);
        }

        async Task ImportarCarpeta()
        {
            using (var d = new FolderBrowserDialog { Description = "Carpeta con drivers (.inf)", ShowNewFolderButton = false })
                if (d.ShowDialog(this) == DialogResult.OK) await Importar(d.SelectedPath);
        }
        async Task ImportarArchivo()
        {
            using (var d = new OpenFileDialog { Filter = "Paquetes de drivers (*.zip;*.cab)|*.zip;*.cab" })
                if (d.ShowDialog(this) == DialogResult.OK) await Importar(d.FileName);
        }
        async Task Importar(string origen)
        {
            if (await Trabajar("Agregando " + Path.GetFileName(origen), (p, ct) => { _registro.Escribir("Agregado: " + Importador.Importar(origen, Path.Combine(_base, "Drivers"))); return Task.FromResult(0); })) await Escanear();
        }

        // ---------- Pantalla ----------

        void RefrescarBiblioteca()
        {
            var firmados = _biblioteca.Paquetes.Where(p => p.TieneCatalogo).ToList();
            _resumenBiblioteca.Text = firmados.Count == 0 ? "Aún no hay drivers. Descarga la biblioteca base en un equipo con internet." :
                Plural(firmados.Count, "driver", "drivers") + " · el más reciente es de " + firmados.Max(p => p.Fecha).ToString("MMMM 'de' yyyy", System.Globalization.CultureInfo.GetCultureInfo("es"));
            var pend = Pendiente.Leer(_base); int n = pend.Sum(p => p.Dispositivos.Count);
            _pendientes.Text = n == 0 ? "No hay hardware pendiente." : Plural(n, "dispositivo", "dispositivos") + " sin driver en " + Plural(pend.Count, "equipo.", "equipos.") + " Conecta el pendrive a un equipo con internet y descárgalos.";
            _bajarPendientes.Enabled = n > 0 && !_ocupada;
        }

        void RefrescarRespaldos()
        {
            _respaldos.Rows.Clear();
            var c = Path.Combine(_base, "Respaldos"); if (!Directory.Exists(c)) return;
            foreach (var d in new DirectoryInfo(c).GetDirectories().Where(x => !x.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.CreationTime))
            {
                int i = _respaldos.Rows.Add(d.Name, d.CreationTime.ToString("dd-MM-yyyy HH:mm"), d.GetDirectories().Length.ToString());
                _respaldos.Rows[i].Tag = d.FullName; _respaldos.Rows[i].Height = Font.Height + 14;
            }
        }

        void Bloquear(bool si)
        {
            foreach (var c in _bloqueables) c.Enabled = !si;
            _tabla.Enabled = !si; _botonCancelar.Visible = si;
        }
        void Estado(string t) => _estado.Text = t;
        void Avance(string t, int i, int n) { Estado(t); _avance.Width = n <= 0 ? 0 : (int)((long)_barra.Width * i / n); }
        void Avisar(string t, MessageBoxIcon i = MessageBoxIcon.Information) => MessageBox.Show(this, t, "Citronella", MessageBoxButtons.OK, i);
        void Abrir(string sub) { var c = Path.Combine(_base, sub); Directory.CreateDirectory(c); Process.Start("explorer.exe", "\"" + c + "\""); }
    }
}
