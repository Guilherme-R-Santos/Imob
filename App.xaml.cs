using System;
using System.Configuration;
using System.Data;
using System.ComponentModel;
using System.Net.Http;
using System.Windows;
using Imob.Services;
using Imob.Services.Pdf;
using Microsoft.Extensions.Configuration;
using PdfSharp.Fonts;

namespace Imob
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application, INotifyPropertyChanged
    {
        public const double AlturaCampo = 36;
        public static IConfiguration Configuration { get; private set; }
        public static HttpClient ClienteAutenticacao { get; private set; }
        public event PropertyChangedEventHandler PropertyChanged;
        public string MensagemVersao { get; private set; } = "";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            _ = VerificarVersaoAsync();
        }

        private async Task VerificarVersaoAsync()
        {
            using var client = new HttpClient { BaseAddress = new Uri(Configuration["Api:BaseUrl"] ?? throw new InvalidOperationException("Configuração 'Api:BaseUrl' não encontrada.")) };
            var resultado = await VersaoService.VerificarAsync(client, VersaoService.VersaoExecutavel(), TimeSpan.FromSeconds(5));
            MensagemVersao = resultado switch
            {
                ResultadoVersao.AtualizacaoDisponivel => "Nova versão disponível. Acione o suporte para atualização.",
                ResultadoVersao.Indisponivel => "Não foi possível verificar a versão.",
                _ => ""
            };
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MensagemVersao)));
        }

        public App()
        {
            Configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                .AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: true)
                .Build();

            ClienteAutenticacao = AutenticacaoService.CriarCliente(new Uri(Configuration["Api:BaseUrl"] ?? throw new InvalidOperationException("Configuração 'Api:BaseUrl' não encontrada.")));

            if (GlobalFontSettings.FontResolver is null)
            {
                GlobalFontSettings.FontResolver = new WindowsFontResolver();
            }
        }
    }
}
