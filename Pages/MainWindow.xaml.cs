using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using Imob.Models;
using Newtonsoft.Json;

namespace Imob
{
    public partial class MainWindow : Window
    {
        private readonly HttpClient client;
        private bool sucessoConect = false;
        private bool isLoggingIn = false;
        private string tokenJwt;
        private DateTime? tokenExpiration;

        private class LoginJwtResponse
        {
            [JsonProperty("token")]
            public string Token { get; set; }

            [JsonProperty("expiration")]
            public DateTime? Expiration { get; set; }

            [JsonProperty("tipo")]
            public string Tipo { get; set; }
        }

        public MainWindow()
        {
            client = new HttpClient();
            var baseUrlApi = App.Configuration["Api:BaseUrl"];
            client.BaseAddress = new Uri(baseUrlApi ?? throw new InvalidOperationException("Configuração 'Api:BaseUrl' não encontrada."));
            InitializeComponent();
            WindowState = WindowState.Maximized;
            Loaded += MainWindow_Loaded;
            LayoutUpdated += AtualizarFundoDoVidro;
        }

        private void AtualizarFundoDoVidro(object sender, EventArgs e)
        {
            if (GlassBackdrop.ActualWidth <= 0 || GlassBackdrop.ActualHeight <= 0) return;

            var posicao = GlassBackdrop.TranslatePoint(new Point(0, 0), LoginBackground);
            var area = new Rect(posicao, new Size(GlassBackdrop.ActualWidth, GlassBackdrop.ActualHeight));
            var fundo = (VisualBrush)GlassBackdrop.Background;
            if (fundo.Viewbox != area) fundo.Viewbox = area;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var response = await client.GetAsync("Usuario/Connect");

                if (response.StatusCode != System.Net.HttpStatusCode.OK)
                {
                    MessageBox.Show("Não foi possível carregar os usuários.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    sucessoConect = true;
                    btnEntrar.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFF77A10"));
                }
            }
            catch (HttpRequestException)
            {
                MessageBox.Show("Não foi possível conectar à API. Verifique a conexão e o certificado HTTPS.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (OperationCanceledException)
            {
                MessageBox.Show("O tempo limite de conexão com a API foi excedido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void ButtonLogin_Click(object sender, RoutedEventArgs e)
        {
            if (isLoggingIn) return;

            var login = txtUsuario.Text;
            var senha = txtSenha.Password;
            var erroValidacao = Imob.Services.AutenticacaoService.ValidarCampos(login, senha);
            if (erroValidacao != null)
            {
                MessageBox.Show(erroValidacao, "Erro", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            isLoggingIn = true;
            if (!sucessoConect)
            {
                MessageBox.Show("Não foi possível carregar os usuários. Entre em contato com o administrador do sistema", "Erro", MessageBoxButton.OK, MessageBoxImage.Warning);
                isLoggingIn = false;
                return;
            }

            try
            {
                using var response = await Imob.Services.AutenticacaoService.LoginAsync(App.ClienteAutenticacao, login, senha);
                if (!response.IsSuccessStatusCode)
                {
                    MessageBox.Show(Imob.Services.AutenticacaoService.MensagemErro(response.StatusCode), "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                var loginResponseJson = await response.Content.ReadAsStringAsync();
                var loginResponse = JsonConvert.DeserializeObject<LoginJwtResponse>(loginResponseJson);

                if (loginResponse == null || string.IsNullOrWhiteSpace(loginResponse.Token))
                {
                    MessageBox.Show("Resposta de autenticação inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    isLoggingIn = false;
                    return;
                }

                tokenJwt = loginResponse.Token;
                tokenExpiration = loginResponse.Expiration;
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(loginResponse.Tipo ?? "Bearer", tokenJwt);

                using var userResponse = await client.GetAsync($"Usuario/ObterPorLogin/{Uri.EscapeDataString(login)}");
                if (!userResponse.IsSuccessStatusCode)
                {
                    MessageBox.Show("Não foi possível obter os dados do usuário. Tente novamente.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    isLoggingIn = false;
                    return;
                }

                var usuarioJson = await userResponse.Content.ReadAsStringAsync();
                var usuarioLogado = JsonConvert.DeserializeObject<UsuarioDAO>(usuarioJson);

                var sistemaWindow = new Sistema();
                sistemaWindow.SetUsuarioLogado(usuarioLogado);
                sistemaWindow.SetAutenticacao(tokenJwt, tokenExpiration, login, senha);
                sistemaWindow.MenuNav.Visibility = Visibility.Hidden;
                sistemaWindow.WindowState = WindowState.Maximized;
                sistemaWindow.Show();
                this.Close();
            }
            catch (HttpRequestException)
            {
                MessageBox.Show("Não foi possível conectar à API. Verifique a conexão e o certificado HTTPS.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (OperationCanceledException)
            {
                MessageBox.Show("O tempo limite de conexão com a API foi excedido. Tente novamente quando a conexão estiver disponível.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (JsonException)
            {
                MessageBox.Show("A API retornou uma resposta de autenticação inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (InvalidOperationException)
            {
                MessageBox.Show("Não foi possível autenticar. Verifique se a configuração da API usa HTTPS e está correta.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                isLoggingIn = false;
            }
        }


        private void btnCriar_Click(object sender, RoutedEventArgs e)
        {
            using var anonimo = new HttpClient { BaseAddress = client.BaseAddress };
            new Imob.Views.Modals.AcessoWindow(this, anonimo, true).ShowDialog();
        }

        private void EsqueciSenha_Click(object sender, RoutedEventArgs e)
        {
            using var anonimo = new HttpClient { BaseAddress = client.BaseAddress };
            new Imob.Views.Modals.AcessoWindow(this, anonimo, false).ShowDialog();
        }
    }
}