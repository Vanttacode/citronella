using System;
using System.Collections.Generic;

namespace Citronella.Nucleo
{
    public sealed class SistemaInfo
    {
        public string Fabricante = "", Modelo = "", Serie = "", Placa = "", Bios = "", Procesador = "", NombreWindows = "";
        public Version Version = new Version(10, 0, 19045);
        /// <summary>1 = estación de trabajo, 2 = controlador de dominio, 3 = servidor.</summary>
        public int TipoProducto = 1;
        /// <summary>amd64, arm64 o x86, como en las decoraciones de los .inf.</summary>
        public string Arquitectura = "amd64";

        public string Titulo => (Fabricante + " " + Modelo).Trim();
        public static SistemaInfo Objetivo(int compilacion) => new SistemaInfo { Version = new Version(10, 0, compilacion) };
    }

    public sealed class Dispositivo
    {
        public string Id = "", Nombre = "", Clase = "";
        public string[] HardwareIds = new string[0], CompatibleIds = new string[0];
        /// <summary>Código del Administrador de dispositivos (28 = sin driver, 22 = deshabilitado...).</summary>
        public int CodigoError;
        public string VersionActual = "", ProveedorActual = "", InfActual = "";
        public DateTime? FechaActual;
        /// <summary>No es un dispositivo leído, sino un chip de la biblioteca base.</summary>
        public bool SoloChip;
    }

    public enum Estado { FaltaDriver, ConError, Generico, Actualizable, Correcto, Deshabilitado, ReinicioPendiente }

    public sealed class Candidato
    {
        public PaqueteInf Paquete;
        public string Descripcion = "", IdCoincidente = "";
        /// <summary>Menor es mejor; mismo criterio que Windows: hardware ID antes que compatible ID.</summary>
        public int Rango;
    }

    public sealed class Evaluacion
    {
        public Dispositivo Dispositivo;
        public Estado Estado;
        public Candidato Mejor;
        public List<Candidato> Extensiones = new List<Candidato>();
        public bool TieneProblema => Estado == Estado.FaltaDriver || Estado == Estado.ConError || Estado == Estado.Generico;
        public bool Instalable => Mejor != null && (TieneProblema || Estado == Estado.Actualizable);
    }

    /// <summary>Lo que el motor necesita del equipo. Permite probar la interfaz sin Windows.</summary>
    public interface IEquipo
    {
        SistemaInfo LeerSistema();
        List<Dispositivo> LeerDispositivos();
    }
}
