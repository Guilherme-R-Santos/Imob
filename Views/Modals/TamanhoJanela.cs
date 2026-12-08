using System;
using System.Windows;

namespace Imob.Views.Modals
{
    internal static class TamanhoJanela
    {
        public static void AjustarAoProprietario(Window janela)
        {
            janela.SourceInitialized += (_, _) =>
            {
                var larguraDisponivel = janela.Owner?.ActualWidth ?? SystemParameters.WorkArea.Width;
                var alturaDisponivel = janela.Owner?.ActualHeight ?? SystemParameters.WorkArea.Height;
                janela.Width = Math.Max(janela.MinWidth, Math.Min(janela.Width, larguraDisponivel - 32));
                janela.Height = Math.Max(janela.MinHeight, Math.Min(janela.Height, alturaDisponivel - 32));
            };
        }
    }
}
