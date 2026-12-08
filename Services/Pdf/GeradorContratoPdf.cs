using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Imob.Models;
using Imob.Models.Documentos.Contratos;
using System.Text;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using System.Globalization;

namespace Imob.Services.Pdf
{
    public class GeradorContratoPdf
    {
        private const double MargemEsquerda = 50;
        private const double MargemDireita = 50;
        private const double MargemSuperior = 70;
        private const double MargemInferior = 95;
        private const double AlturaLinha = 16;
        private const double EspacoBloco = 6;
        private const double AlturaLinhaRodape = 11;
        private const string RodapeLinha1 = "Estrada dos Bandeirantes, 470, sala 719, Jacarepagua, Rio de Janeiro";
        private const string RodapeLinha2 = "e-mail:forumimoveisrj.com.br - Tel/whatsapp: (21) 98224-6367";

        private static readonly XFont FonteCorpo = new XFont("Times New Roman", 12, XFontStyleEx.Regular);
        private static readonly XFont FonteTitulo = new XFont("Times New Roman", 14, XFontStyleEx.Bold);
        private static readonly XFont FonteTituloPrincipal = new XFont("Times New Roman", 20, XFontStyleEx.Bold);
        private static readonly XFont FonteRodape = new XFont("Times New Roman", 9, XFontStyleEx.Regular);
        private static readonly XFont FonteMarca = new XFont("Times New Roman", 8, XFontStyleEx.BoldItalic);
        private static readonly Guid PastaDownloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid folderId, uint flags, IntPtr token, out IntPtr path);

        public void CriarContratoLocacao(ContratoDAO contrato)
        {
            using var document = GerarDocumento(contrato);
            var folderId = PastaDownloads;
            Marshal.ThrowExceptionForHR(SHGetKnownFolderPath(ref folderId, 0, IntPtr.Zero, out var path));
            string pasta;
            try
            {
                pasta = Marshal.PtrToStringUni(path) ?? throw new InvalidOperationException("Não foi possível localizar a pasta Downloads.");
            }
            finally
            {
                Marshal.FreeCoTaskMem(path);
            }

            var filename = Path.Combine(pasta, $"Contrato-{contrato.Id}-{Guid.NewGuid():N}.pdf");
            using (var stream = new FileStream(filename, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                document.Save(stream, false);
            }

            try
            {
                Process.Start(new ProcessStartInfo(filename) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
            {
                throw new InvalidOperationException($"O contrato foi salvo em {filename}, mas não foi possível abri-lo: {ex.Message}", ex);
            }
        }

        public byte[] GerarContratoLocacao(ContratoDAO contrato)
        {
            using var document = GerarDocumento(contrato);
            using var stream = new System.IO.MemoryStream();
            document.Save(stream, false);
            return stream.ToArray();
        }

        private static PdfDocument GerarDocumento(ContratoDAO contrato)
        {
            ArgumentNullException.ThrowIfNull(contrato);

            var model = ContratoLocacaoPdfModel.FromContrato(contrato);
            var document = new PdfDocument();
            document.Info.Title = "Teste";
            document.Info.Subject = "Teste pdf";
            using var contexto = CriarContexto(document);
            RenderizarMarcaPrimeiraFolha(contexto);
            RenderizarTituloPrincipal(contexto, model.Titulo);
            contexto.Y = 110;

            foreach (var bloco in model.Blocos)
            {
                RenderizarBloco(contexto, bloco);
            }

            RenderizarRodape(contexto);
            return document;
        }

        private static RenderContext CriarContexto(PdfDocument document)
        {
            var page = document.AddPage();
            page.Size = PageSize.A4;
            page.Orientation = PageOrientation.Portrait;

            return new RenderContext
            {
                Document = document,
                Page = page,
                Graphics = XGraphics.FromPdfPage(page),
                Y = MargemSuperior
            };
        }

        private static void NovaPagina(RenderContext contexto)
        {
            RenderizarRodape(contexto);
            contexto.Graphics.Dispose();
            var page = contexto.Document.AddPage();
            page.Size = PageSize.A4;
            page.Orientation = PageOrientation.Portrait;

            contexto.Page = page;
            contexto.Graphics = XGraphics.FromPdfPage(page);
            contexto.Y = MargemSuperior;
        }

        private static void GarantirEspaco(RenderContext contexto, double alturaNecessaria)
        {
            var limiteInferior = contexto.Page.Height.Point - MargemInferior;
            if (contexto.Y + alturaNecessaria <= limiteInferior)
            {
                return;
            }

            NovaPagina(contexto);
        }

        private static void RenderizarTituloPrincipal(RenderContext contexto, string titulo)
        {
            var larguraPagina = contexto.Page.Width.Point;
            contexto.Graphics.DrawString(titulo, FonteTituloPrincipal, XBrushes.Black, new XRect(0, 50, contexto.Page.Width, contexto.Page.Height), XStringFormats.TopCenter);

            var tituloSize = contexto.Graphics.MeasureString(titulo, FonteTituloPrincipal);
            var linhaInicioX = (larguraPagina - tituloSize.Width) / 2;
            var linhaFimX = linhaInicioX + tituloSize.Width;
            contexto.Graphics.DrawLine(XPens.Black, linhaInicioX, 80, linhaFimX, 80);
        }

        private static void RenderizarBloco(RenderContext contexto, ContratoPdfBlocoModel bloco)
        {
            switch (bloco.Tipo)
            {
                case ContratoPdfBlocoTipo.Titulo:
                    RenderizarTexto(contexto, bloco.Texto, FonteTitulo, bloco.Recuo, centralizado: bloco.Centralizado, sublinhar: bloco.Sublinhado, espacoDepois: EspacoBloco + 4);
                    break;
                case ContratoPdfBlocoTipo.Paragrafo:
                    RenderizarTexto(contexto, bloco.Texto, bloco.Negrito ? FonteTitulo : FonteCorpo, bloco.Recuo, espacoDepois: EspacoBloco);
                    break;
                case ContratoPdfBlocoTipo.Lista:
                    foreach (var item in bloco.Itens)
                    {
                        RenderizarTexto(contexto, $"• {item}", FonteCorpo, bloco.Recuo, espacoDepois: 2);
                    }
                    contexto.Y += 4;
                    break;
                case ContratoPdfBlocoTipo.Divisoria:
                    GarantirEspaco(contexto, 28);
                    contexto.Y += 8;
                    contexto.Graphics.DrawLine(XPens.Black, MargemEsquerda, contexto.Y, contexto.Page.Width.Point - MargemDireita, contexto.Y);
                    contexto.Y += 20;
                    break;
                case ContratoPdfBlocoTipo.Espaco:
                    contexto.Y += bloco.Espaco;
                    break;
            }
        }

        private static void RenderizarTexto(RenderContext contexto, string texto, XFont fonte, int recuo = 0, bool centralizado = false, bool sublinhar = false, double espacoDepois = EspacoBloco)
        {
            if (string.IsNullOrWhiteSpace(texto))
            {
                return;
            }

            var x = MargemEsquerda + recuo;
            var largura = contexto.Page.Width.Point - x - MargemDireita;

            if (centralizado)
            {
                GarantirEspaco(contexto, AlturaLinha + espacoDepois);
                contexto.Graphics.DrawString(texto, fonte, XBrushes.Black, new XRect(0, contexto.Y, contexto.Page.Width.Point, AlturaLinha), XStringFormats.TopCenter);

                if (sublinhar)
                {
                    var tamanho = contexto.Graphics.MeasureString(texto, fonte);
                    var inicioX = (contexto.Page.Width.Point - tamanho.Width) / 2;
                    contexto.Graphics.DrawLine(XPens.Black, inicioX, contexto.Y + AlturaLinha, inicioX + tamanho.Width, contexto.Y + AlturaLinha);
                }

                contexto.Y += AlturaLinha + espacoDepois;
                return;
            }

            var linhas = QuebrarTexto(contexto.Graphics, texto, fonte, largura);
            GarantirEspaco(contexto, (linhas.Count * AlturaLinha) + espacoDepois);

            foreach (var linha in linhas)
            {
                var rectLinha = new XRect(x, contexto.Y, largura, AlturaLinha);
                contexto.Graphics.DrawString(linha, fonte, XBrushes.Black, rectLinha, XStringFormats.TopLeft);
                contexto.Y += AlturaLinha;
            }

            contexto.Y += espacoDepois;
        }

        private static void RenderizarRodape(RenderContext contexto)
        {
            var yLinha1 = contexto.Page.Height.Point - MargemInferior + 34;
            var yLinha2 = yLinha1 + AlturaLinhaRodape;

            contexto.Graphics.DrawString(RodapeLinha1, FonteRodape, XBrushes.Black,
                new XRect(0, yLinha1, contexto.Page.Width.Point, AlturaLinhaRodape), XStringFormats.TopCenter);

            contexto.Graphics.DrawString(RodapeLinha2, FonteRodape, XBrushes.Black,
                new XRect(0, yLinha2, contexto.Page.Width.Point, AlturaLinhaRodape), XStringFormats.TopCenter);
        }

        private static void RenderizarMarcaPrimeiraFolha(RenderContext contexto)
        {
            const double origemX = 12;
            const double origemY = 8;
            const double larguraMaxima = 100;
            const double alturaMaxima = 84;
            var recursoLogo = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/LogoImob.png"));
            if (recursoLogo is null)
            {
                throw new InvalidOperationException("Não foi possível carregar o recurso LogoImob.png.");
            }

            using var streamLogo = recursoLogo.Stream;
            using var logo = XImage.FromStream(streamLogo);
            var escala = Math.Min(larguraMaxima / logo.PointWidth, alturaMaxima / logo.PointHeight);
            var larguraLogo = logo.PointWidth * escala;
            var alturaLogo = logo.PointHeight * escala;
            contexto.Graphics.DrawImage(logo, origemX, origemY, larguraLogo, alturaLogo);

        }

        private static List<string> QuebrarTexto(XGraphics graphics, string texto, XFont fonte, double larguraMaxima)
        {
            var linhasResultado = new List<string>();
            var partes = texto.Replace("\r", string.Empty).Split('\n');

            foreach (var parte in partes)
            {
                if (string.IsNullOrWhiteSpace(parte))
                {
                    linhasResultado.Add(string.Empty);
                    continue;
                }

                var palavras = parte.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var linhaAtual = new StringBuilder();

                foreach (var palavra in palavras)
                {
                    var textoTeste = linhaAtual.Length == 0 ? palavra : $"{linhaAtual} {palavra}";

                    if (graphics.MeasureString(textoTeste, fonte).Width <= larguraMaxima)
                    {
                        linhaAtual.Clear();
                        linhaAtual.Append(textoTeste);
                        continue;
                    }

                    if (linhaAtual.Length > 0)
                    {
                        linhasResultado.Add(linhaAtual.ToString());
                    }

                    linhaAtual.Clear();
                    linhaAtual.Append(palavra);
                }

                if (linhaAtual.Length > 0)
                {
                    linhasResultado.Add(linhaAtual.ToString());
                }
            }

            return linhasResultado;
        }

        private sealed class RenderContext : IDisposable
        {
            public required PdfDocument Document { get; init; }
            public required PdfPage Page { get; set; }
            public required XGraphics Graphics { get; set; }
            public double Y { get; set; }

            public void Dispose()
            {
                Graphics.Dispose();
            }
        }
    }
}
