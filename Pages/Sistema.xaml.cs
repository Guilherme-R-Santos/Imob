using Imob.Models;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using Microsoft.Identity.Client;
using Newtonsoft.Json;
using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Runtime.ConstrainedExecution;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using static System.Runtime.InteropServices.JavaScript.JSType;
using System.IO;
using System.IO.Enumeration;
using System.Collections.ObjectModel;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Threading;
using System.Windows.Threading;
using System.Linq;
using System.Globalization;
using Imob.Services.Pdf;

namespace Imob
{
    public partial class Sistema : Window
    {
        private const int TokenSafetyMarginMinutes = 5;

        private const int LarguraPadraoFoto = 1920;
        private const int AlturaPadraoFoto = 1080;
        private const long TamanhoMaximoFotoBytes = 2 * 1024 * 1024;

        public static HttpClient HttpClientFixo { get; } = CriarHttpClient();

        public UsuarioDAO UsuarioLogado { get; set; }
        public string TokenJwt { get; private set; }
        public DateTime? TokenExpiration { get; private set; }

        private string _loginSessao;
        private string _senhaSessao;
        private bool _renovacaoSuspensa;
        private readonly SemaphoreSlim _tokenRefreshSemaphore = new SemaphoreSlim(1, 1);
        private readonly DispatcherTimer _tokenRefreshTimer;

        private class LoginJwtResponse
        {
            [JsonProperty("token")]
            public string Token { get; set; }

            [JsonProperty("expiration")]
            public DateTime? Expiration { get; set; }

            [JsonProperty("tipo")]
            public string Tipo { get; set; }
        }

        private ObservableCollection<ImageSource> _fotosSelecionadasPreview = new ObservableCollection<ImageSource>();

        private List<byte[]> _fotosSelecionadasBinario = new List<byte[]>();

        private readonly Dictionary<ComboBox, string> _comboBoxSearchBuffer = new Dictionary<ComboBox, string>();

        private readonly Dictionary<ComboBox, DateTime> _comboBoxSearchBufferTimestamp = new Dictionary<ComboBox, DateTime>();

        private static readonly TimeSpan ComboBoxSearchBufferReset = TimeSpan.FromSeconds(1.2);

		private List<int?> _fotoIdsPreview = new List<int?>();

		private List<int> _fotosRemovidas = new List<int>();

        private int _idImovelCadastrado;
        private int? _idContratoVisualizado;
        private int? _proprietarioContratoVisualizado;
        private bool _administradorRepasse;
        private bool _permissaoRepasseVerificada;
        private ConfiguracaoRepasseTela _repasseContratoCriar = new();
        private ConfiguracaoRepasseTela _repasseContratoVisualizar = new();
        private ConfiguracaoRepasseTela _repasseCobrancaCriar = new();
        private ConfiguracaoRepasseTela _repasseCobrancaVisualizar = new();

        private sealed class ConfiguracaoRepasseTela
        {
            public bool Automatico { get; set; }
            public ContaRepasse Conta1 { get; set; }
            public ContaRepasse Conta2 { get; set; }
            public int? ProprietarioRevisadoId { get; set; }
        }

        private List<ClienteDAO> _proprietariosContratoCriar = new List<ClienteDAO>();
        private List<ImovelDAO> _imoveisContratoCriar = new List<ImovelDAO>();
        private List<ClienteDAO> _locatariosContratoCriar = new List<ClienteDAO>();
        private List<ClienteDAO> _fiadoresContratoCriar = new List<ClienteDAO>();

        private List<ClienteDAO> _proprietariosContratoVisualizar = new List<ClienteDAO>();
        private List<ImovelDAO> _imoveisContratoVisualizar = new List<ImovelDAO>();
        private List<ClienteDAO> _locatariosContratoVisualizar = new List<ClienteDAO>();

        private bool _atualizandoCombosContratoCriar;
        private bool _atualizandoCombosContratoVisualizar;

        private async void TxtBoxCep_TextChanged(object sender, TextChangedEventArgs e)
        {
            await PreencherEnderecoPorCepAsync(TxtBoxCep, TxtBoxLogradouro, TxtBoxBairro, TxtBoxCidade, TxtBoxEstado, TxtBoxPais);
        }

        private async void TxtBoxCepEditar_TextChanged(object sender, TextChangedEventArgs e)
        {
            await PreencherEnderecoPorCepAsync(TxtBoxCepEditar, TxtBoxLogradouroEditar, TxtBoxBairroEditar, TxtBoxCidadeEditar, TxtBoxEstadoEditar, TxtBoxPaisEditar);
        }

        private static async Task PreencherEnderecoPorCepAsync(TextBox cepBox, TextBox logradouro, TextBox bairro, TextBox cidade, TextBox estado, TextBox pais)
        {
            if (!cepBox.IsKeyboardFocusWithin) return;

            var cep = Imob.Services.CepService.SomenteDigitos(cepBox.Text);
            if (cep.Length != 8) return;

            try
            {
                var endereco = await Imob.Services.CepService.ConsultarAsync(cep);

                // Ignora
                if (endereco == null || Imob.Services.CepService.SomenteDigitos(cepBox.Text) != cep) return;

                logradouro.Text = endereco.Endereco;
                bairro.Text = endereco.Bairro;
                cidade.Text = endereco.Cidade;
                estado.Text = endereco.Uf;
                pais.Text = "Brasil";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Não foi possível consultar o CEP: {ex.Message}", "Consulta de CEP", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static HttpClient CriarHttpClient()
        {
            var client = new HttpClient();
            client.DefaultRequestHeaders.Accept.Clear();
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            var baseUrlApi = App.Configuration["Api:BaseUrl"];
            client.BaseAddress = new Uri(baseUrlApi ?? throw new InvalidOperationException("Configuração 'Api:BaseUrl' não encontrada."));
            return client;
        }

        private void AtualizarCabecalhosAutenticacao()
        {
            HttpClientFixo.DefaultRequestHeaders.Authorization = null;
            HttpClientFixo.DefaultRequestHeaders.Remove("X-Token-Expiration");

            if (!string.IsNullOrWhiteSpace(TokenJwt))
            {
                HttpClientFixo.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenJwt);
            }

            if (TokenExpiration.HasValue)
            {
                HttpClientFixo.DefaultRequestHeaders.Add("X-Token-Expiration", TokenExpiration.Value.ToUniversalTime().ToString("O"));
            }
        }

        public void SetUsuarioLogado(UsuarioDAO usuarioLogado)
        {
            UsuarioLogado = usuarioLogado;
            UsuarioAtivo.Content = UsuarioLogado.Login;
        }

        public void SetAutenticacao(string tokenJwt, DateTime? tokenExpiration, string loginSessao = null, string senhaSessao = null)
        {
            TokenJwt = tokenJwt;
            TokenExpiration = tokenExpiration;
            _loginSessao = loginSessao;
            _senhaSessao = senhaSessao;
            AtualizarCabecalhosAutenticacao();
            _ = RenovarTokenSeNecessarioAsync();
        }

        private void AdicionarAcoesDaSessao()
        {
            var painel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var aviso = new TextBlock { Foreground = (Brush)new BrushConverter().ConvertFromString("#3F2412"), TextWrapping = TextWrapping.Wrap, MaxWidth = 300, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
            aviso.SetBinding(TextBlock.TextProperty, new Binding(nameof(App.MensagemVersao)) { Source = Application.Current });
            var botao = new Button { Content = "Alterar senha", Style = (Style)FindResource("ModernButton"), Height = 36 };
            botao.Click += AlterarSenha_Click;
            painel.Children.Add(aviso);
            painel.Children.Add(botao);
            Grid.SetColumn(painel, 2);
            NavBar.Children.Add(painel);
        }

        private void AlterarSenha_Click(object sender, RoutedEventArgs e)
        {
            new Imob.Views.Modals.AlterarSenhaWindow(this, AlterarSenhaAsync).ShowDialog();
        }

        private async Task<string> AlterarSenhaAsync(string atual, string nova, string confirmacao)
        {
            var validacao = Imob.Services.AcessoService.ValidarSenha(atual, nova, confirmacao);
            if (validacao != null) return validacao;
            await _tokenRefreshSemaphore.WaitAsync();
            try
            {
                var erro = await Imob.Services.AcessoService.AlterarSenhaAsync(HttpClientFixo, atual, nova, confirmacao);
                if (erro == null)
                {
                    _senhaSessao = null;
                    _tokenRefreshTimer.Stop();
                }
                return erro;
            }
            finally { _tokenRefreshSemaphore.Release(); }
        }

        private bool TokenProximoDaExpiracao()
        {
            if (!TokenExpiration.HasValue)
            {
                return false;
            }

            var limiteSeguranca = TokenExpiration.Value.ToUniversalTime().AddMinutes(-TokenSafetyMarginMinutes);
            return DateTime.UtcNow >= limiteSeguranca;
        }

        private async Task RenovarTokenSeNecessarioAsync()
        {
            if (_renovacaoSuspensa || !TokenProximoDaExpiracao())
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(_loginSessao) || string.IsNullOrWhiteSpace(_senhaSessao))
            {
                return;
            }

            await _tokenRefreshSemaphore.WaitAsync();
            try
            {
                if (_renovacaoSuspensa || !TokenProximoDaExpiracao() || string.IsNullOrWhiteSpace(_loginSessao) || string.IsNullOrWhiteSpace(_senhaSessao))
                {
                    return;
                }

                using var response = await Imob.Services.AutenticacaoService.LoginAsync(App.ClienteAutenticacao, _loginSessao, _senhaSessao);

                if (!response.IsSuccessStatusCode)
                {
                    SuspenderRenovacao(Imob.Services.AutenticacaoService.MensagemErro(response.StatusCode));
                    return;
                }

                var loginResponseJson = await response.Content.ReadAsStringAsync();
                var loginResponse = JsonConvert.DeserializeObject<LoginJwtResponse>(loginResponseJson);

                if (loginResponse == null || string.IsNullOrWhiteSpace(loginResponse.Token))
                {
                    SuspenderRenovacao("A API retornou uma resposta de autenticação inválida.");
                    return;
                }

                TokenJwt = loginResponse.Token;
                TokenExpiration = loginResponse.Expiration;
                AtualizarCabecalhosAutenticacao();
            }
            catch (HttpRequestException)
            {
                SuspenderRenovacao("Não foi possível conectar à API. Verifique a conexão e o certificado HTTPS.");
            }
            catch (OperationCanceledException)
            {
                SuspenderRenovacao("O tempo limite de conexão com a API foi excedido.");
            }
            catch (JsonException)
            {
                SuspenderRenovacao("A API retornou uma resposta de autenticação inválida.");
            }
            catch (InvalidOperationException)
            {
                SuspenderRenovacao("Verifique se a configuração da API usa HTTPS e está correta.");
            }
            finally
            {
                _tokenRefreshSemaphore.Release();
            }
        }

        private void SuspenderRenovacao(string mensagem)
        {
            _renovacaoSuspensa = true;
            _senhaSessao = null;
            _tokenRefreshTimer.Stop();
            MessageBox.Show($"Não foi possível renovar a sessão. {mensagem}\nEntre novamente quando necessário.", "Autenticação", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // Funções auxilires Inicio

        public void FecharPanelsAtivos()
        {
            if (ProprietariosPanel.Visibility == Visibility.Visible) ProprietariosPanel.Visibility = Visibility.Hidden;
            
            if (LocatariosPanel.Visibility == Visibility.Visible) LocatariosPanel.Visibility = Visibility.Hidden;
            
            if (FiadoresPanel.Visibility == Visibility.Visible) FiadoresPanel.Visibility = Visibility.Hidden;
            
            if (ImoveisPanel.Visibility == Visibility.Visible) ImoveisPanel.Visibility = Visibility.Hidden;
            
            if (ContratosPanel.Visibility == Visibility.Visible) ContratosPanel.Visibility = Visibility.Hidden;
            
            if (VistoriasPanel.Visibility == Visibility.Visible) VistoriasPanel.Visibility = Visibility.Hidden;

            if (CobrancasPanel.Visibility == Visibility.Visible) CobrancasPanel.Visibility = Visibility.Hidden;
        }

        public async Task AdicionarItensGridImoveis()
        {
            try
            {
                var listaImoveis = await ImovelDAO.GetImoveis(HttpClientFixo);
                ImoveisDataGrid.ItemsSource = listaImoveis;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar imóveis: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public async Task AdicionarItensGridProprietarios()
        {
            try
            {
                var listaProprietarios = await ClienteDAO.GetProprietarios(HttpClientFixo);
                ProprietariosDataGrid.ItemsSource = listaProprietarios;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar proprietários: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public async Task AdicionarItensGridLocatários()
        {
            try
            {
                var listaLocatarios = await ClienteDAO.GetLocatários(HttpClientFixo);
                LocatariosDataGrid.ItemsSource = listaLocatarios;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar locatários: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public async Task AdicionarItensGridFiadores()
        {
            try
            {
                var listaFiadores = await ClienteDAO.GetFiadores(HttpClientFixo);
                FiadoresDataGrid.ItemsSource = listaFiadores;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar fiadores: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public async Task AdicionarItensGridContratos()
        {
            try
            {
                var listaContratos = await ContratoDAO.GetContratos(HttpClientFixo);
                ContratosDataGrid.ItemsSource = listaContratos;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar contratos: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public async Task AdicionarItensGridCobrancas()
        {
            try
            {
                var listaCobrancas = await CobrancaDAO.GetCobrancas(HttpClientFixo);
                foreach (var cobranca in listaCobrancas)
                {
                    cobranca.Selecionada = false;
                }

                CobrancasDataGrid.ItemsSource = listaCobrancas;
                AtualizarAcaoInativacaoCobrancasEmLote();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar cobranças: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public async Task AdicionarItensComboProprietarios()
        {
            List<ClienteDAO> listaClientes = await ClienteDAO.GetProprietarios(HttpClientFixo);

            foreach (ClienteDAO cliente in listaClientes)
            {
                ComboProprietarios.Items.Add(cliente.Nome.ToString());
            }
        }

        public void AdicionarItensComboIntencoes()
        {
            List<IntencaoDAO> ListaIntencoes = IntencaoDAO.GetIntencao(HttpClientFixo);

            foreach (IntencaoDAO intencao in ListaIntencoes)
            {
                ComboIntencao.Items.Add(intencao.Nome.ToString());
            }
        }

        public void AdicionarItensComboTiposImovel()
        {
            List<TipoImovelDAO> ListaTiposImovel = TipoImovelDAO.GetTipoImovel(HttpClientFixo);
            foreach (TipoImovelDAO tipoImovel in ListaTiposImovel)
            {
                ComboTipoImovel.Items.Add(tipoImovel.Nome.ToString());
            }
        }

        public void AdicionarItensComboFinalidades()
        {
            var listaFinalidades = Imob.Models.DAOs.FinalidadeDAO.GetFinalidades(HttpClientFixo);
            foreach (var finalidade in listaFinalidades)
            {
                ComboFinalidade.Items.Add(finalidade.Nome.ToString());
            }
        }

        private void ComboBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (sender is not ComboBox comboBox || string.IsNullOrWhiteSpace(e.Text))
            {
                return;
            }

            AtualizarBuscaComboBox(comboBox, e.Text);
            e.Handled = true;
        }

        private void ComboBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not ComboBox comboBox)
            {
                return;
            }

            if (e.Key == System.Windows.Input.Key.Back)
            {
                if (!_comboBoxSearchBuffer.TryGetValue(comboBox, out var termoAtual) || string.IsNullOrEmpty(termoAtual))
                {
                    return;
                }

                termoAtual = termoAtual[..^1];
                DefinirBuscaComboBox(comboBox, termoAtual);
                e.Handled = true;
                return;
            }

            if (e.Key == System.Windows.Input.Key.Space)
            {
                AtualizarBuscaComboBox(comboBox, " ");
                e.Handled = true;
                return;
            }

            if (e.Key == System.Windows.Input.Key.Escape)
            {
                LimparBuscaComboBox(comboBox);
                RestaurarFiltroComboBox(comboBox);
                comboBox.Text = string.Empty;
                comboBox.SelectedItem = null;
            }
        }

        private void ComboBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is not ComboBox comboBox)
            {
                return;
            }

            comboBox.DropDownClosed -= ComboBox_DropDownClosed;
            comboBox.DropDownClosed += ComboBox_DropDownClosed;
        }

        private void ComboBox_DropDownClosed(object sender, EventArgs e)
        {
            if (sender is not ComboBox comboBox)
            {
                return;
            }

            RestaurarFiltroComboBox(comboBox);

            if (comboBox.SelectedItem != null)
            {
                comboBox.Text = ObterTextoItemComboBox(comboBox, comboBox.SelectedItem);
            }

            LimparBuscaComboBox(comboBox);
        }

        private void AtualizarBuscaComboBox(ComboBox comboBox, string termoDigitado)
        {
            _comboBoxSearchBuffer.TryGetValue(comboBox, out var termoAtual);
            _comboBoxSearchBufferTimestamp.TryGetValue(comboBox, out var ultimaDigitacao);

            if (DateTime.UtcNow - ultimaDigitacao > ComboBoxSearchBufferReset)
            {
                termoAtual = string.Empty;
            }

            DefinirBuscaComboBox(comboBox, (termoAtual ?? string.Empty) + termoDigitado);
        }

        private void DefinirBuscaComboBox(ComboBox comboBox, string termo)
        {
            _comboBoxSearchBuffer[comboBox] = termo;
            _comboBoxSearchBufferTimestamp[comboBox] = DateTime.UtcNow;

            if (comboBox.IsEditable)
            {
                comboBox.Text = termo ?? string.Empty;
                if (comboBox.Template.FindName("PART_EditableTextBox", comboBox) is TextBox editavel)
                {
                    editavel.SelectionStart = editavel.Text.Length;
                    editavel.SelectionLength = 0;
                }
            }

            if (string.IsNullOrWhiteSpace(termo))
            {
                comboBox.SelectedItem = null;
                RestaurarFiltroComboBox(comboBox);
                comboBox.IsDropDownOpen = true;
                return;
            }

            var termoNormalizado = termo.Trim();
            comboBox.SelectedItem = null;
            AplicarFiltroComboBox(comboBox, termoNormalizado);
        }

        private void AplicarFiltroComboBox(ComboBox comboBox, string termo)
        {
            comboBox.Items.Filter = item =>
            {
                if (item == null)
                {
                    return false;
                }

                var textoItem = ObterTextoItemComboBox(comboBox, item);
                return !string.IsNullOrWhiteSpace(textoItem) &&
                       textoItem.IndexOf(termo, StringComparison.CurrentCultureIgnoreCase) >= 0;
            };

            comboBox.Items.Refresh();
            comboBox.IsDropDownOpen = true;

            comboBox.Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var item in comboBox.Items)
                {
                    if (comboBox.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement elemento)
                    {
                        elemento.BringIntoView();
                        break;
                    }
                }

                if (comboBox.Template.FindName("PART_EditableTextBox", comboBox) is TextBox editavel)
                {
                    editavel.Focus();
                    editavel.SelectionStart = editavel.Text.Length;
                    editavel.SelectionLength = 0;
                }
            }), DispatcherPriority.Background);
        }

        private static string ObterTextoItemComboBox(ComboBox comboBox, object item)
        {
            if (item is ComboBoxItem comboBoxItem)
            {
                return comboBoxItem.Content?.ToString() ?? string.Empty;
            }

            var caminhoTexto = TextSearch.GetTextPath(comboBox);
            if (string.IsNullOrWhiteSpace(caminhoTexto))
            {
                caminhoTexto = comboBox.DisplayMemberPath;
            }

            if (!string.IsNullOrWhiteSpace(caminhoTexto))
            {
                var propriedade = item.GetType().GetProperty(caminhoTexto, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (propriedade != null)
                {
                    return propriedade.GetValue(item)?.ToString() ?? string.Empty;
                }
            }

            return item.ToString() ?? string.Empty;
        }

        private void LimparBuscaComboBox(ComboBox comboBox)
        {
            _comboBoxSearchBuffer.Remove(comboBox);
            _comboBoxSearchBufferTimestamp.Remove(comboBox);
        }

        private static void RestaurarFiltroComboBox(ComboBox comboBox)
        {
            comboBox.Items.Filter = null;
            comboBox.Items.Refresh();
        }

        private static string NormalizarTextoComparacao(string valor)
        {
            if (string.IsNullOrWhiteSpace(valor))
            {
                return string.Empty;
            }

            var normalizado = valor.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();

            foreach (var ch in normalizado)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString().ToLowerInvariant();
        }

        private static bool ModalidadeEhFiador(ModalidadeContratoDAO modalidade)
        {
            var nome = NormalizarTextoComparacao(modalidade?.Nome);
            return nome.Contains("fiador");
        }

        private static bool ModalidadeEhSeguroFianca(ModalidadeContratoDAO modalidade)
        {
            var nome = NormalizarTextoComparacao(modalidade?.Nome);
            return nome.Contains("seguro fianca") || nome.Contains("segurofianca");
        }

        private static int? ObterIdEntidade(object entidade)
        {
            if (entidade == null)
            {
                return null;
            }

            var propriedadeId = entidade.GetType().GetProperty("Id", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (propriedadeId == null)
            {
                return null;
            }

            var valor = propriedadeId.GetValue(entidade);
            return valor switch
            {
                int idInt => idInt,
                long idLong => (int)idLong,
                _ => null
            };
        }

        private static void RestaurarSelecaoPorId<T>(ComboBox comboBox, int? idSelecionado) where T : class
        {
            if (!idSelecionado.HasValue)
            {
                comboBox.SelectedItem = null;
                return;
            }

            var item = comboBox.Items.OfType<T>()
                .FirstOrDefault(x => ObterIdEntidade(x) == idSelecionado.Value);
            comboBox.SelectedItem = item;
        }

        private ComboBox? ObterComboContratoFiador2Visualizar()
        {
            return FindName("ComboContratoFiador2Visualizar") as ComboBox;
        }

        private void AtualizarPermissoesModalidadeCriar()
        {
            var modalidade = ComboModalidadeContratoCriar.SelectedItem as ModalidadeContratoDAO;
            var habilitaFiador = ModalidadeEhFiador(modalidade);
            var habilitaSeguro = ModalidadeEhSeguroFianca(modalidade);

            ComboContratoFiadorCriar.IsEnabled = habilitaFiador;
            ComboContratoFiador2Criar.IsEnabled = habilitaFiador;
            if (!habilitaFiador)
            {
                ComboContratoFiadorCriar.SelectedItem = null;
                ComboContratoFiadorCriar.Text = string.Empty;
                ComboContratoFiador2Criar.SelectedItem = null;
                ComboContratoFiador2Criar.Text = string.Empty;
            }

            AtualizarFiltroFiadoresCriar();

            TxtContratoPropostaSegFiancaCriar.IsReadOnly = !habilitaSeguro;
            TxtContratoApoliceSegFiancaCriar.IsReadOnly = !habilitaSeguro;

            if (!habilitaSeguro)
            {
                TxtContratoPropostaSegFiancaCriar.Background = new SolidColorBrush(Color.FromRgb(243, 243, 243));
                TxtContratoPropostaSegFiancaCriar.Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 136));
                TxtContratoPropostaSegFiancaCriar.BorderBrush = new SolidColorBrush(Color.FromRgb(224, 224, 224));
                TxtContratoPropostaSegFiancaCriar.ToolTip = "Disponível apenas para modalidade Seguro fiança.";

                TxtContratoApoliceSegFiancaCriar.Background = new SolidColorBrush(Color.FromRgb(243, 243, 243));
                TxtContratoApoliceSegFiancaCriar.Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 136));
                TxtContratoApoliceSegFiancaCriar.BorderBrush = new SolidColorBrush(Color.FromRgb(224, 224, 224));
                TxtContratoApoliceSegFiancaCriar.ToolTip = "Disponível apenas para modalidade Seguro fiança.";
            }
            else
            {
                TxtContratoPropostaSegFiancaCriar.ClearValue(TextBox.BackgroundProperty);
                TxtContratoPropostaSegFiancaCriar.ClearValue(TextBox.ForegroundProperty);
                TxtContratoPropostaSegFiancaCriar.ClearValue(TextBox.BorderBrushProperty);
                TxtContratoPropostaSegFiancaCriar.ToolTip = null;

                TxtContratoApoliceSegFiancaCriar.ClearValue(TextBox.BackgroundProperty);
                TxtContratoApoliceSegFiancaCriar.ClearValue(TextBox.ForegroundProperty);
                TxtContratoApoliceSegFiancaCriar.ClearValue(TextBox.BorderBrushProperty);
                TxtContratoApoliceSegFiancaCriar.ToolTip = null;
            }

            if (!habilitaSeguro)
            {
                TxtContratoPropostaSegFiancaCriar.Clear();
                TxtContratoApoliceSegFiancaCriar.Clear();
            }
        }

        private void AtualizarPermissoesModalidadeVisualizar()
        {
            var modalidade = ComboModalidadeContratoVisualizar.SelectedItem as ModalidadeContratoDAO;
            var habilitaFiador = ModalidadeEhFiador(modalidade);
            var habilitaSeguro = ModalidadeEhSeguroFianca(modalidade);

            ComboContratoFiadorVisualizar.IsEnabled = habilitaFiador;
            if (!habilitaFiador)
            {
                ComboContratoFiadorVisualizar.SelectedItem = null;
                ComboContratoFiadorVisualizar.Text = string.Empty;
            }

            TxtContratoPropostaSegFiancaVisualizar.IsReadOnly = !habilitaSeguro;
            TxtContratoApoliceSegFiancaVisualizar.IsReadOnly = !habilitaSeguro;

            if (!habilitaSeguro)
            {
                TxtContratoPropostaSegFiancaVisualizar.Background = new SolidColorBrush(Color.FromRgb(243, 243, 243));
                TxtContratoPropostaSegFiancaVisualizar.Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 136));
                TxtContratoPropostaSegFiancaVisualizar.BorderBrush = new SolidColorBrush(Color.FromRgb(224, 224, 224));
                TxtContratoPropostaSegFiancaVisualizar.ToolTip = "Disponível apenas para modalidade Seguro fiança.";

                TxtContratoApoliceSegFiancaVisualizar.Background = new SolidColorBrush(Color.FromRgb(243, 243, 243));
                TxtContratoApoliceSegFiancaVisualizar.Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 136));
                TxtContratoApoliceSegFiancaVisualizar.BorderBrush = new SolidColorBrush(Color.FromRgb(224, 224, 224));
                TxtContratoApoliceSegFiancaVisualizar.ToolTip = "Disponível apenas para modalidade Seguro fiança.";
            }
            else
            {
                TxtContratoPropostaSegFiancaVisualizar.ClearValue(TextBox.BackgroundProperty);
                TxtContratoPropostaSegFiancaVisualizar.ClearValue(TextBox.ForegroundProperty);
                TxtContratoPropostaSegFiancaVisualizar.ClearValue(TextBox.BorderBrushProperty);
                TxtContratoPropostaSegFiancaVisualizar.ToolTip = null;

                TxtContratoApoliceSegFiancaVisualizar.ClearValue(TextBox.BackgroundProperty);
                TxtContratoApoliceSegFiancaVisualizar.ClearValue(TextBox.ForegroundProperty);
                TxtContratoApoliceSegFiancaVisualizar.ClearValue(TextBox.BorderBrushProperty);
                TxtContratoApoliceSegFiancaVisualizar.ToolTip = null;
            }

            if (!habilitaSeguro)
            {
                TxtContratoPropostaSegFiancaVisualizar.Clear();
                TxtContratoApoliceSegFiancaVisualizar.Clear();
            }
        }

        private void AtualizarFiltroProprietarioImovelCriar(bool proprietarioOrigem)
        {
            if (_atualizandoCombosContratoCriar)
            {
                return;
            }

            _atualizandoCombosContratoCriar = true;
            try
            {
                var proprietarioSelecionado = ComboContratoProprietarioCriar.SelectedItem as ClienteDAO;
                var imovelSelecionado = ComboContratoImovelCriar.SelectedItem as ImovelDAO;

                if (proprietarioOrigem)
                {
                    var idProprietario = proprietarioSelecionado?.Id;
                    var imoveisFiltrados = _imoveisContratoCriar
                        .Where(i => !idProprietario.HasValue || i.Proprietario?.Id == idProprietario.Value)
                        .ToList();

                    var imovelIdSelecionado = imovelSelecionado?.Id;

                    ComboContratoProprietarioCriar.ItemsSource = _proprietariosContratoCriar;
                    ComboContratoImovelCriar.ItemsSource = imoveisFiltrados;

                    RestaurarSelecaoPorId<ClienteDAO>(ComboContratoProprietarioCriar, proprietarioSelecionado?.Id);
                    RestaurarSelecaoPorId<ImovelDAO>(ComboContratoImovelCriar, imovelIdSelecionado);

                    if (ComboContratoImovelCriar.SelectedItem == null)
                    {
                        ComboContratoImovelCriar.SelectedItem = null;
                    }
                }
                else
                {
                    var proprietariosFiltrados = _proprietariosContratoCriar
                        .Where(p => imovelSelecionado == null || p.Id == imovelSelecionado.Proprietario?.Id)
                        .ToList();

                    ComboContratoImovelCriar.ItemsSource = _imoveisContratoCriar;
                    ComboContratoProprietarioCriar.ItemsSource = proprietariosFiltrados;

                    RestaurarSelecaoPorId<ImovelDAO>(ComboContratoImovelCriar, imovelSelecionado?.Id);

                    var proprietarioId = imovelSelecionado?.Proprietario?.Id ?? proprietarioSelecionado?.Id;
                    RestaurarSelecaoPorId<ClienteDAO>(ComboContratoProprietarioCriar, proprietarioId);
                }
            }
            finally
            {
                _atualizandoCombosContratoCriar = false;
            }
        }

        private void AtualizarFiltroProprietarioImovelVisualizar(bool proprietarioOrigem)
        {
            if (_atualizandoCombosContratoVisualizar)
            {
                return;
            }

            _atualizandoCombosContratoVisualizar = true;
            try
            {
                var proprietarioSelecionado = ComboContratoProprietarioVisualizar.SelectedItem as ClienteDAO;
                var imovelSelecionado = ComboContratoImovelVisualizar.SelectedItem as ImovelDAO;

                if (proprietarioOrigem)
                {
                    var idProprietario = proprietarioSelecionado?.Id;
                    var imoveisFiltrados = _imoveisContratoVisualizar
                        .Where(i => !idProprietario.HasValue || i.Proprietario?.Id == idProprietario.Value)
                        .ToList();

                    var imovelIdSelecionado = imovelSelecionado?.Id;

                    ComboContratoProprietarioVisualizar.ItemsSource = _proprietariosContratoVisualizar;
                    ComboContratoImovelVisualizar.ItemsSource = imoveisFiltrados;

                    RestaurarSelecaoPorId<ClienteDAO>(ComboContratoProprietarioVisualizar, proprietarioSelecionado?.Id);
                    RestaurarSelecaoPorId<ImovelDAO>(ComboContratoImovelVisualizar, imovelIdSelecionado);
                }
                else
                {
                    var proprietariosFiltrados = _proprietariosContratoVisualizar
                        .Where(p => imovelSelecionado == null || p.Id == imovelSelecionado.Proprietario?.Id)
                        .ToList();

                    ComboContratoImovelVisualizar.ItemsSource = _imoveisContratoVisualizar;
                    ComboContratoProprietarioVisualizar.ItemsSource = proprietariosFiltrados;

                    RestaurarSelecaoPorId<ImovelDAO>(ComboContratoImovelVisualizar, imovelSelecionado?.Id);

                    var proprietarioId = imovelSelecionado?.Proprietario?.Id ?? proprietarioSelecionado?.Id;
                    RestaurarSelecaoPorId<ClienteDAO>(ComboContratoProprietarioVisualizar, proprietarioId);
                }
            }
            finally
            {
                _atualizandoCombosContratoVisualizar = false;
            }
        }

        private void AtualizarFiltroContratantesCriar()
        {
            if (_atualizandoCombosContratoCriar)
            {
                return;
            }

            _atualizandoCombosContratoCriar = true;
            try
            {
                AtualizarItensContratante(
                    _locatariosContratoCriar,
                    ComboContratoContratante1Criar,
                    ComboContratoContratante2Criar,
                    ComboContratoContratante3Criar,
                    ComboContratoContratante4Criar);
            }
            finally
            {
                _atualizandoCombosContratoCriar = false;
            }
        }

        private void AtualizarFiltroContratantesVisualizar()
        {
            if (_atualizandoCombosContratoVisualizar)
            {
                return;
            }

            _atualizandoCombosContratoVisualizar = true;
            try
            {
                AtualizarItensContratante(
                    _locatariosContratoVisualizar,
                    ComboContratoContratante1Visualizar,
                    ComboContratoContratante2Visualizar,
                    ComboContratoContratante3Visualizar,
                    ComboContratoContratante4Visualizar);
            }
            finally
            {
                _atualizandoCombosContratoVisualizar = false;
            }
        }

        private void AtualizarFiltroFiadoresCriar()
        {
            if (_atualizandoCombosContratoCriar)
            {
                return;
            }

            _atualizandoCombosContratoCriar = true;
            try
            {
                var combos = new[] { ComboContratoFiadorCriar, ComboContratoFiador2Criar };
                var selecionados = combos
                    .Select(combo => combo.SelectedItem as ClienteDAO)
                    .ToArray();

                for (var i = 0; i < combos.Length; i++)
                {
                    var idAtual = selecionados[i]?.Id;
                    var idsOutros = selecionados
                        .Where((selecionado, indice) => indice != i && selecionado != null)
                        .Select(selecionado => selecionado.Id)
                        .ToHashSet();

                    var itens = _fiadoresContratoCriar
                        .Where(fiador => !idsOutros.Contains(fiador.Id) || (idAtual.HasValue && fiador.Id == idAtual.Value))
                        .ToList();

                    combos[i].ItemsSource = itens;
                    RestaurarSelecaoPorId<ClienteDAO>(combos[i], idAtual);
                }
            }
            finally
            {
                _atualizandoCombosContratoCriar = false;
            }
        }

        private static void AtualizarItensContratante(
            List<ClienteDAO> baseLocatarios,
            ComboBox combo1,
            ComboBox combo2,
            ComboBox combo3,
            ComboBox combo4)
        {
            var combos = new[] { combo1, combo2, combo3, combo4 };
            var selecionados = combos
                .Select(c => c.SelectedItem as ClienteDAO)
                .ToArray();

            for (var i = 0; i < combos.Length; i++)
            {
                var idAtual = selecionados[i]?.Id;
                var idsOutros = selecionados
                    .Where((s, indice) => indice != i && s != null)
                    .Select(s => s.Id)
                    .ToHashSet();

                var itens = baseLocatarios
                    .Where(l => !idsOutros.Contains(l.Id) || (idAtual.HasValue && l.Id == idAtual.Value))
                    .ToList();

                combos[i].ItemsSource = itens;
                RestaurarSelecaoPorId<ClienteDAO>(combos[i], idAtual);
            }
        }

        private bool PossuiContratantesRepetidos(params ClienteDAO[] contratantes)
        {
            var ids = contratantes
                .Where(c => c != null)
                .Select(c => c.Id)
                .ToList();

            return ids.Count != ids.Distinct().Count();
        }

        private void ComboModalidadeContratoCriar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AtualizarPermissoesModalidadeCriar();
        }

        private void ComboModalidadeContratoVisualizar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AtualizarPermissoesModalidadeVisualizar();
        }

        private void ComboContratoProprietarioCriar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AtualizarFiltroProprietarioImovelCriar(true);
        }

        private void ComboContratoImovelCriar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AtualizarFiltroProprietarioImovelCriar(false);
        }

        private void ComboContratoProprietarioVisualizar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AtualizarFiltroProprietarioImovelVisualizar(true);
        }

        private void ComboContratoImovelVisualizar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AtualizarFiltroProprietarioImovelVisualizar(false);
        }

        private void ComboContratanteCriar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AtualizarFiltroContratantesCriar();
        }

        private void ComboContratanteVisualizar_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AtualizarFiltroContratantesVisualizar();
        }

        // Funções auxilires Fim

        private readonly Views.ValidacaoCadastroPessoa _validacaoProprietarioCriar;
        private readonly Views.ValidacaoCadastroPessoa _validacaoProprietarioEditar;
        private readonly Views.ValidacaoCadastroPessoa _validacaoLocatarioCriar;
        private readonly Views.ValidacaoCadastroPessoa _validacaoLocatarioEditar;
        private readonly Views.ValidacaoCadastroPessoa _validacaoFiadorCriar;
        private readonly Views.ValidacaoCadastroPessoa _validacaoFiadorEditar;
        private readonly Views.ValidacaoCadastroPessoa _validacaoTestemunhasCriar;
        private readonly Views.ValidacaoCadastroPessoa _validacaoTestemunhasEditar;
        private readonly Views.ValidacaoModal _validacaoImovelCriar, _validacaoImovelEditar;
        private readonly Views.ValidacaoModal _validacaoContratoCriar, _validacaoContratoEditar;
        private readonly Views.ValidacaoModal _validacaoCobrancaCriar, _validacaoCobrancaEditar;

        public Sistema()
        {

            InitializeComponent();
            AdicionarAcoesDaSessao();
            _validacaoProprietarioCriar = new(ProprietarioModalOverlayCriar, false, TxtProprietarioNomeCriar, TxtProprietarioCpfCnpjCriar, TxtProprietarioNacionalidadeCriar, TxtProprietarioEstadoCivilCriar, TxtProprietarioEmailCriar, DpProprietarioNascimentoCriar);
            _validacaoProprietarioEditar = new(ProprietarioModalOverlayEditar, true, TxtProprietarioNomeEditar, TxtProprietarioCpfCnpjEditar, TxtProprietarioNacionalidadeEditar, TxtProprietarioEstadoCivilEditar, TxtProprietarioEmailEditar, DpProprietarioNascimentoEditar);
            _validacaoLocatarioCriar = new(LocatarioModalOverlayCriar, false, TxtLocatarioNomeCriar, TxtLocatarioCpfCnpjCriar, TxtLocatarioNacionalidadeCriar, TxtLocatarioEstadoCivilCriar, TxtLocatarioEmailCriar, DpLocatarioNascimentoCriar);
            _validacaoLocatarioEditar = new(LocatarioModalOverlayEditar, true, TxtLocatarioNomeEditar, TxtLocatarioCpfCnpjEditar, TxtLocatarioNacionalidadeEditar, TxtLocatarioEstadoCivilEditar, TxtLocatarioEmailEditar, DpLocatarioNascimentoEditar);
            _validacaoFiadorCriar = new(FiadorModalOverlayCriar, false, TxtFiadorNomeCriar, TxtFiadorCpfCnpjCriar, TxtFiadorNacionalidadeCriar, TxtFiadorEstadoCivilCriar, TxtFiadorEmailCriar, DpFiadorNascimentoCriar);
            _validacaoFiadorEditar = new(FiadorModalOverlayEditar, true, TxtFiadorNomeEditar, TxtFiadorCpfCnpjEditar, TxtFiadorNacionalidadeEditar, TxtFiadorEstadoCivilEditar, TxtFiadorEmailEditar, DpFiadorNascimentoEditar);
            _validacaoTestemunhasCriar = new(ContratoModalOverlayCriar, false, TxtContratoTestemunha1Criar, TxtContratoTestemunha2Criar, TxtContratoTestemunha3Criar);
            _validacaoTestemunhasEditar = new(ContratoModalOverlayVisualizar, true, TxtContratoTestemunha1Visualizar, TxtContratoTestemunha2Visualizar, TxtContratoTestemunha3Visualizar);
            _validacaoImovelCriar = new(ImovelModalOverlayCriar, false, (ComboProprietarios, "Proprietário"), (ComboIntencao, "Intenção"), (ComboTipoImovel, "Tipo do imóvel"), (ComboFinalidade, "Finalidade"), (TxtBoxCep, "CEP"), (TxtBoxLogradouro, "Logradouro"), (TxtBoxNumero, "Número"), (TxtBoxPais, "País"), (TxtBoxEstado, "Estado"), (TxtBoxCidade, "Cidade"), (TxtBoxBairro, "Bairro"), (TxtBoxMetragem, "Metragem"), (TxtBoxValorVenda, "Valor Venda"), (TxtBoxValorLocacao, "Valor Locação"));
            _validacaoImovelEditar = new(ImovelModalOverlayEditar, true, (ComboProprietariosEditar, "Proprietário"), (ComboIntencaoEditar, "Intenção"), (ComboTipoImovelEditar, "Tipo do imóvel"), (ComboFinalidadeEditar, "Finalidade"), (TxtBoxCepEditar, "CEP"), (TxtBoxLogradouroEditar, "Logradouro"), (TxtBoxNumeroEditar, "Número"), (TxtBoxPaisEditar, "País"), (TxtBoxEstadoEditar, "Estado"), (TxtBoxCidadeEditar, "Cidade"), (TxtBoxBairroEditar, "Bairro"), (TxtBoxMetragemEditar, "Metragem"), (TxtBoxValorVendaEditar, "Valor Venda"), (TxtBoxValorLocacaoEditar, "Valor Locação"));
            _validacaoContratoCriar = new(ContratoModalOverlayCriar, false, (TxtContratoNomeCriar, "Nome"), (ComboTipoContratoCriar, "Tipo de Contrato"), (ComboModalidadeContratoCriar, "Modalidade"), (ComboObjetoContratoCriar, "Objeto do Contrato"), (ComboContratoProprietarioCriar, "Proprietário"), (ComboContratoImovelCriar, "Imóvel"), (ComboContratoContratante1Criar, "Contratante 1"), (DpContratoDataInicioCriar, "Data Início"), (TxtContratoPrazoMesesCriar, "Prazo (meses)"), (TxtContratoValorCriar, "Valor do Contrato"), (DpContratoVencimentoCriar, "Vencimento (dia)"));
            _validacaoContratoEditar = new(ContratoModalOverlayVisualizar, true, (TxtContratoNomeVisualizar, "Nome"), (ComboTipoContratoVisualizar, "Tipo de Contrato"), (ComboModalidadeContratoVisualizar, "Modalidade"), (ComboObjetoContratoVisualizar, "Objeto do Contrato"), (ComboContratoProprietarioVisualizar, "Proprietário"), (ComboContratoImovelVisualizar, "Imóvel"), (ComboContratoContratante1Visualizar, "Contratante 1"), (DpContratoDataInicioVisualizar, "Data Início"), (TxtContratoPrazoMesesVisualizar, "Prazo (meses)"), (TxtContratoValorVisualizar, "Valor do Contrato"), (TxtContratoVencimentoVisualizar, "Vencimento (dia)"));
            _validacaoCobrancaCriar = new(CobrancaModalOverlayCriar, false, (TxtCobrancaNomeCriar, "Nome"), (ComboCobrancaContratoCriar, "Contrato"), (ComboTipoCobrancaCriar, "Tipo de Cobrança"), (TxtCobrancaValorCriar, "Valor"), (DpCobrancaVencimentoCriar, "Vencimento"));
            _validacaoCobrancaEditar = new(CobrancaModalOverlayVisualizar, true, (TxtCobrancaNomeVisualizar, "Nome"), (ComboCobrancaContratoVisualizar, "Contrato"), (ComboTipoCobrancaVisualizar, "Tipo de Cobrança"), (TxtCobrancaValorVisualizar, "Valor"), (DpCobrancaVencimentoVisualizar, "Vencimento"));
            ComboIntencao.SelectionChanged += (_, _) => AtualizarObrigatoriedadeValoresImovel(_validacaoImovelCriar, ComboIntencao, TxtBoxValorVenda, TxtBoxValorLocacao);
            ComboIntencaoEditar.SelectionChanged += (_, _) => AtualizarObrigatoriedadeValoresImovel(_validacaoImovelEditar, ComboIntencaoEditar, TxtBoxValorVendaEditar, TxtBoxValorLocacaoEditar);
            AtualizarObrigatoriedadeValoresImovel(_validacaoImovelCriar, ComboIntencao, TxtBoxValorVenda, TxtBoxValorLocacao);
            AtualizarObrigatoriedadeValoresImovel(_validacaoImovelEditar, ComboIntencaoEditar, TxtBoxValorVendaEditar, TxtBoxValorLocacaoEditar);
            WindowState = WindowState.Maximized;
            LayoutUpdated += AtualizarFundoDoVidro;

            _tokenRefreshTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMinutes(1)
            };
            _tokenRefreshTimer.Tick += async (_, __) => await RenovarTokenSeNecessarioAsync();
            _tokenRefreshTimer.Start();
            Closed += (_, __) => _tokenRefreshTimer.Stop();

            FotosSelecionadasList.ItemsSource = _fotosSelecionadasPreview;
			FotosSelecionadasListEditar.ItemsSource = _fotosSelecionadasPreview;

            ComboModalidadeContratoCriar.SelectionChanged += ComboModalidadeContratoCriar_SelectionChanged;
            ComboModalidadeContratoVisualizar.SelectionChanged += ComboModalidadeContratoVisualizar_SelectionChanged;
            ComboContratoProprietarioCriar.SelectionChanged += ComboContratoProprietarioCriar_SelectionChanged;
            ComboContratoImovelCriar.SelectionChanged += ComboContratoImovelCriar_SelectionChanged;
            ComboContratoProprietarioVisualizar.SelectionChanged += ComboContratoProprietarioVisualizar_SelectionChanged;
            ComboContratoImovelVisualizar.SelectionChanged += ComboContratoImovelVisualizar_SelectionChanged;
            ComboContratoContratante1Criar.SelectionChanged += ComboContratanteCriar_SelectionChanged;
            ComboContratoContratante2Criar.SelectionChanged += ComboContratanteCriar_SelectionChanged;
            ComboContratoContratante3Criar.SelectionChanged += ComboContratanteCriar_SelectionChanged;
            ComboContratoContratante4Criar.SelectionChanged += ComboContratanteCriar_SelectionChanged;
            ComboContratoFiadorCriar.SelectionChanged += (_, __) => AtualizarFiltroFiadoresCriar();
            ComboContratoFiador2Criar.SelectionChanged += (_, __) => AtualizarFiltroFiadoresCriar();
            ComboContratoContratante1Visualizar.SelectionChanged += ComboContratanteVisualizar_SelectionChanged;
            ComboContratoContratante2Visualizar.SelectionChanged += ComboContratanteVisualizar_SelectionChanged;
            ComboContratoContratante3Visualizar.SelectionChanged += ComboContratanteVisualizar_SelectionChanged;
            ComboContratoContratante4Visualizar.SelectionChanged += ComboContratanteVisualizar_SelectionChanged;

            AtualizarPermissoesModalidadeCriar();
            AtualizarPermissoesModalidadeVisualizar();

            ImgPwrOff.MouseEnter += (s, e) =>
            {
                var circle = CircPwrOff;
                Mouse.OverrideCursor = Cursors.Hand;
                circle.Fill = new SolidColorBrush(Color.FromRgb(200, 200, 200));

            };

            ImgPwrOff.MouseLeave += (s, e) =>
            {
                var circle = CircPwrOff;

                Mouse.OverrideCursor = Cursors.Arrow;
                circle.Fill = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            };

            RetangLogo.MouseEnter += (s, e) => {
                var ret = RetangLogo;
                Mouse.OverrideCursor = Cursors.Hand;
            };

            RetangLogo.MouseLeave += (s, e) =>
            {
                var ret = RetangLogo;
                Mouse.OverrideCursor = Cursors.Arrow;
            };

            LogoNav.MouseEnter += (s, e) =>
            {
                var ret = RetangLogo;
                Mouse.OverrideCursor = Cursors.Hand;
            };

            LogoNav.MouseLeave += (s, e) =>
            {
                var ret = RetangLogo;
                Mouse.OverrideCursor = Cursors.Arrow;
            };

            // Mouse Enter and Leave Events Fim

            //Click Events Inicio

            RetangLogo.MouseDown += (s, e) =>
            {
                var ret = RetangLogo;

                var visibilidadeMenu = MenuNav.Visibility;
                if (visibilidadeMenu == Visibility.Visible)
                {
                    MenuNav.Visibility = Visibility.Collapsed;
                    ret.Fill = new SolidColorBrush(Color.FromRgb(255, 255, 255));

                }
                else
                {
                    MenuNav.Visibility = Visibility.Visible;
                    ret.Fill = new SolidColorBrush(Color.FromRgb(200, 200, 200));
                }
            };

            ImgPwrOff.MouseDown += (s, e) =>
            {
                var result = MessageBox.Show("Tem certeza que deseja sair do sistema?", "Sair", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    var loginWindow = new MainWindow();
                    loginWindow.Show();
                    this.Close();
                }
            };

            LogoNav.MouseDown += (s, e) =>
            {
                var ret = RetangLogo;
                
                var visibilidadeMenu = MenuNav.Visibility;
                if (visibilidadeMenu == Visibility.Visible)
                {
                    MenuNav.Visibility = Visibility.Collapsed;
                    ret.Fill = new SolidColorBrush(Color.FromRgb(255, 255, 255));

                }
                else
                {
                    MenuNav.Visibility = Visibility.Visible;
                    ret.Fill = new SolidColorBrush(Color.FromRgb(200, 200, 200));
                }
            };
        }

        private void AtualizarFundoDoVidro(object sender, EventArgs e)
        {
            AtualizarRecorteDoVidro(MenuGlassBackdrop);
            AtualizarRecorteDoVidro(PanelGlassBackdrop);
        }

        private void AtualizarRecorteDoVidro(Border vidro)
        {
            if (!vidro.IsVisible || vidro.ActualWidth <= 0 || vidro.ActualHeight <= 0) return;

            var posicao = vidro.TranslatePoint(new Point(0, 0), SistemaBackground);
            var area = new Rect(posicao, new Size(vidro.ActualWidth, vidro.ActualHeight));
            var fundo = (VisualBrush)vidro.Background;
            if (fundo.Viewbox != area) fundo.Viewbox = area;
        }

        private async void ImoveisTree_MouseDown(object sender, MouseButtonEventArgs e)
        {
            FecharPanelsAtivos();

            await AdicionarItensGridImoveis();
            ImoveisPanel.Visibility = Visibility.Visible;
        }

        private async void ContratosTree_MouseDown(object sender, MouseButtonEventArgs e)
        {
            FecharPanelsAtivos();

            await AdicionarItensGridContratos();
            ContratosPanel.Visibility = Visibility.Visible;
        }

        private async void CobrancasTree_MouseDown(object sender, MouseButtonEventArgs e)
        {
            FecharPanelsAtivos();

            await AdicionarItensGridCobrancas();
            CobrancasPanel.Visibility = Visibility.Visible;
        }

        private async void ProprietariosTree_MouseDown(object sender, MouseButtonEventArgs e)
        {
            FecharPanelsAtivos();

            await AdicionarItensGridProprietarios();

            ProprietariosPanel.Visibility = Visibility.Visible;
        }

        private async void LocatariosTree_MouseDown(object sender, MouseButtonEventArgs e)
        {
            FecharPanelsAtivos();

            await AdicionarItensGridLocatários();

            LocatariosPanel.Visibility = Visibility.Visible;
        }

        private async void FiadoresTree_MouseDown(object sender, MouseButtonEventArgs e)
        {
            FecharPanelsAtivos();

            await AdicionarItensGridFiadores();

            FiadoresPanel.Visibility = Visibility.Visible;
        }

        private void VistoriaTreeListar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            FecharPanelsAtivos();
            VistoriasPanel.Visibility = Visibility.Visible;
        }

        private void BtnAdicionarImovel_Click(object sender, RoutedEventArgs e)
        {
            Task task = AdicionarItensComboProprietarios();
            AdicionarItensComboIntencoes();
            AdicionarItensComboTiposImovel();
            AdicionarItensComboFinalidades();
            ImovelModalOverlayCriar.Visibility = Visibility.Visible;
        }

        private void BtnFecharModalImovel_Click(object sender, RoutedEventArgs e)
        {
            ImovelModalOverlayCriar.Visibility = Visibility.Hidden;
            ComboProprietarios.Items.Clear();
            ComboIntencao.Items.Clear();
            ComboTipoImovel.Items.Clear();
            ComboFinalidade.Items.Clear();
            TxtBoxCep.Clear();
            TxtBoxLogradouro.Clear();
            TxtBoxNumero.Clear();
            TxtBoxPais.Clear();
            TxtBoxEstado.Clear();
            TxtBoxCidade.Clear();
            TxtBoxBairro.Clear();
            TxtBoxComplemento.Clear();
            TxtBoxCondominio.Clear();
            TxtBoxObservacoes.Clear();
            TxtBoxDescricao.Clear();
            TxtBoxMetragem.Clear();
            TxtBoxValorVenda.Clear();
            TxtBoxValorLocacao.Clear();
            TxtBoxIptu.Clear();
            TxtBoxTaxaIncendio.Clear();
            TxtBoxForo.Clear();
            TxtBoxQuartos.Clear();
            TxtBoxBanheiros.Clear();
            TxtBoxVagas.Clear();
            TxtBoxAndar.Clear();
            TxtBoxAndares.Clear();
        }

        private static bool TryParseInteiroOpcional(string texto, out int valor)
        {
            valor = 0;
            return string.IsNullOrWhiteSpace(texto) || int.TryParse(texto, out valor);
        }

        private static bool TryParseDecimalOpcional(string texto, out decimal? valor)
        {
            valor = null;
            if (string.IsNullOrWhiteSpace(texto)) return true;
            if (!decimal.TryParse(texto, out var convertido)) return false;
            valor = convertido;
            return true;
        }

        private static void AtualizarObrigatoriedadeValoresImovel(Views.ValidacaoModal validacao, ComboBox intencao, TextBox venda, TextBox locacao)
        {
            var texto = (intencao.SelectedItem as string)?.Trim();
            validacao.DefinirObrigatorio(venda, texto != null && texto.IndexOf("venda", StringComparison.OrdinalIgnoreCase) >= 0);
            validacao.DefinirObrigatorio(locacao, texto != null && texto.IndexOf("locação", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool ValidarImovelObrigatorio(Views.ValidacaoModal validacao, ComboBox intencao, TextBox venda, TextBox locacao)
        {
            var texto = (intencao.SelectedItem as string)?.Trim();
            bool exigeVenda = texto != null && texto.IndexOf("venda", StringComparison.OrdinalIgnoreCase) >= 0;
            bool exigeLocacao = texto != null && texto.IndexOf("locação", StringComparison.OrdinalIgnoreCase) >= 0;
            var ignorados = new List<Control>();
            if (!exigeVenda) ignorados.Add(venda);
            if (!exigeLocacao) ignorados.Add(locacao);
            bool valido = validacao.Validar(ignorados.ToArray());
            if (!valido) MessageBox.Show("Por favor, preencha os campos obrigatórios. (*)", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            if (texto != null && !exigeVenda && !exigeLocacao)
            {
                MessageBox.Show("Intenção não reconhecida para validação de valores: " + texto, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            return valido;
        }

        private async void CadastrarImovelBanco(object sender, RoutedEventArgs e)
        {
            if (!ValidarImovelObrigatorio(_validacaoImovelCriar, ComboIntencao, TxtBoxValorVenda, TxtBoxValorLocacao)) return;
            var clienteSelecionado = ComboProprietarios.SelectedItem as string;
            var intencaoSelecionada = ComboIntencao.SelectedItem as string;
            var tipoImovelSelecionado = ComboTipoImovel.SelectedItem as string;
            var finalidadeSelecionada = ComboFinalidade.SelectedItem as string;

            if (string.IsNullOrWhiteSpace(clienteSelecionado) ||
                string.IsNullOrWhiteSpace(intencaoSelecionada) ||
                string.IsNullOrWhiteSpace(tipoImovelSelecionado) ||
                string.IsNullOrWhiteSpace(finalidadeSelecionada) ||
                string.IsNullOrWhiteSpace(TxtBoxCep.Text) ||
                string.IsNullOrWhiteSpace(TxtBoxLogradouro.Text) ||
                string.IsNullOrWhiteSpace(TxtBoxNumero.Text) ||
                string.IsNullOrWhiteSpace(TxtBoxPais.Text) ||
                string.IsNullOrWhiteSpace(TxtBoxEstado.Text) ||
                string.IsNullOrWhiteSpace(TxtBoxCidade.Text) ||
                string.IsNullOrWhiteSpace(TxtBoxBairro.Text))
            {
                MessageBox.Show("Por favor, preencha todos os campos obrigatórios. (*)", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!int.TryParse(TxtBoxMetragem.Text, out int metragem))
            {
                MessageBox.Show("Metragem inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxQuartos.Text, out int quartos))
            {
                MessageBox.Show("Quartos inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxBanheiros.Text, out int banheiros))
            {
                MessageBox.Show("Banheiros inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxVagas.Text, out int vagas))
            {
                MessageBox.Show("Vagas inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxAndar.Text, out int andar))
            {
                MessageBox.Show("Andar inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxAndares.Text, out int andares))
            {
                MessageBox.Show("Andares inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            double valorVenda = 0;

            if (TxtBoxValorVenda.Text != "" && !double.TryParse(TxtBoxValorVenda.Text, out valorVenda))
            {
                MessageBox.Show("Valor de venda inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            double valorLocacao = 0;

            if (TxtBoxValorLocacao.Text != "" && !double.TryParse(TxtBoxValorLocacao.Text, out valorLocacao))
            {
                MessageBox.Show("Valor de locação inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            double iptu = 0;

            if (TxtBoxIptu.Text != "" && !double.TryParse(TxtBoxIptu.Text, out iptu))
            {
                MessageBox.Show("IPTU inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            double taxaIncendio = 0;

            if (TxtBoxTaxaIncendio.Text != "" && !double.TryParse(TxtBoxTaxaIncendio.Text, out taxaIncendio))
            {
                MessageBox.Show("Taxa de Incêndio inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            double foro = 0;

            if (TxtBoxForo.Text != "" && !double.TryParse(TxtBoxForo.Text, out foro)) {
                MessageBox.Show("Foro inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!int.TryParse(TxtBoxNumero.Text, out int numero))
            {
                MessageBox.Show("Número inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            double condominio = 0;

            if (TxtBoxCondominio.Text != "" && !double.TryParse(TxtBoxCondominio.Text, out condominio))
            {
                MessageBox.Show("Condomínio inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var complemento = TxtBoxComplemento.Text;
            var observacao = TxtBoxObservacoes.Text;
            var descricao = TxtBoxDescricao.Text;
            var inscricaoIptu = TxtBoxInscricaoIptu.Text;
            var numeroCbmerj = TxtBoxNumeroCbmerj.Text;

            ImovelDTO imovel = new ImovelDTO();

            if (observacao != null)
            {
                imovel.Observacao = observacao;
            }

            if (descricao != null)
            {
                imovel.Descricao = descricao;
            }

            if (complemento != null)
            {
                imovel.Complemento = complemento;
            }

            imovel.Proprietario = ClienteDAO.GetIdPorNome(clienteSelecionado, HttpClientFixo);
            imovel.TipoImovel = TipoImovelDAO.GetIdPorNome(tipoImovelSelecionado, HttpClientFixo);
            imovel.Intencao = IntencaoDAO.GetIdPorNome(intencaoSelecionada, HttpClientFixo);
            imovel.Finalidade = Imob.Models.DAOs.FinalidadeDAO.GetIdPorNome(finalidadeSelecionada, HttpClientFixo);
            imovel.Cep = TxtBoxCep.Text;
            imovel.Logradouro = TxtBoxLogradouro.Text;
            imovel.Numero = int.Parse(TxtBoxNumero.Text);
            imovel.Bairro = TxtBoxBairro.Text;
            imovel.Cidade = TxtBoxCidade.Text;
            imovel.Estado = TxtBoxEstado.Text;
            imovel.Pais = TxtBoxPais.Text;
            imovel.Metragem = metragem;
            imovel.Quartos = quartos;
            imovel.Banheiros = banheiros;
            imovel.Vagas = vagas;
            imovel.Andar = andar;
            imovel.Andares = andares;
            imovel.ValorVenda = (decimal)valorVenda;
            imovel.ValorLocacao = (decimal)valorLocacao;
            imovel.Condominio = (decimal)condominio;
            imovel.Iptu = (decimal?)iptu;
            imovel.TaxaIncendio = (decimal?)taxaIncendio;
            imovel.Foro = (decimal?)foro;
            imovel.InscricaoIptu = inscricaoIptu;
            imovel.NumeroCbmerj = numeroCbmerj;
            imovel.Cadastrador = UsuarioLogado.Id;



            int idImovel = await imovel.CadastrarImovel(HttpClientFixo);

            _idImovelCadastrado = idImovel;

            MessageBox.Show("Imóvel cadastrado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

            ComboProprietarios.Items.Clear();
            ComboIntencao.Items.Clear();
            ComboTipoImovel.Items.Clear();
            ComboFinalidade.Items.Clear();
            TxtBoxCep.Clear();
            TxtBoxLogradouro.Clear();
            TxtBoxNumero.Clear();
            TxtBoxPais.Clear();
            TxtBoxEstado.Clear();
            TxtBoxCidade.Clear();
            TxtBoxBairro.Clear();
            TxtBoxComplemento.Clear();
            TxtBoxCondominio.Clear();
            TxtBoxObservacoes.Clear();
            TxtBoxDescricao.Clear();
            TxtBoxMetragem.Clear();
            TxtBoxValorVenda.Clear();
            TxtBoxValorLocacao.Clear();
            TxtBoxIptu.Clear();
            TxtBoxTaxaIncendio.Clear();
            TxtBoxForo.Clear();
            TxtBoxQuartos.Clear();
            TxtBoxBanheiros.Clear();
            TxtBoxVagas.Clear();
            TxtBoxAndar.Clear();
            TxtBoxAndares.Clear();

            ImovelModalOverlayCriar.Visibility = Visibility.Hidden;
            await AdicionarItensGridImoveis();

            ImovelFotosModalOverlayCriar.Visibility = Visibility.Visible;

        }

        private async void BtnAtualizar_Click(object sender, RoutedEventArgs e)
        {
            await AdicionarItensGridImoveis();  
        }

        private async void BtnAtualizarProprietarios_Click(object sender, RoutedEventArgs e)
        {
            await AdicionarItensGridProprietarios();
        }

        private async void BtnAtualizarLocatarios_Click(object sender, RoutedEventArgs e)
        {
            await AdicionarItensGridLocatários();
        }

        private async void BtnAtualizarFiadores_Click(object sender, RoutedEventArgs e)
        {
            await AdicionarItensGridFiadores();
        }

        private async void BtnAtualizarContratos_Click(object sender, RoutedEventArgs e)
        {
            await AdicionarItensGridContratos();
        }

        private async void BtnAtualizarCobrancas_Click(object sender, RoutedEventArgs e)
        {
            await AdicionarItensGridCobrancas();
        }

        private async Task AtualizarPermissaoRepasseAsync()
        {
            _administradorRepasse = false;
            _permissaoRepasseVerificada = false;
            try
            {
                using var resposta = await HttpClientFixo.GetAsync("Repasse/PorCobranca/0");
                if (resposta.StatusCode == System.Net.HttpStatusCode.OK)
                {
                    _administradorRepasse = true;
                    _permissaoRepasseVerificada = true;
                }
                else if (resposta.StatusCode == System.Net.HttpStatusCode.Forbidden)
                    _permissaoRepasseVerificada = true;
                else
                    MessageBox.Show($"Não foi possível verificar a permissão de repasse (HTTP {(int)resposta.StatusCode}). Salvar permanecerá indisponível para evitar perda de configurações.", "Repasses", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException)
            {
                MessageBox.Show("Não foi possível verificar a permissão de repasse: " + ex.Message, "Repasses", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            var visibilidade = _administradorRepasse ? Visibility.Visible : Visibility.Collapsed;
            BtnRepasseContratoCriar.Visibility = visibilidade;
            BtnRepasseContratoVisualizar.Visibility = visibilidade;
            BtnRepasseCobrancaCriar.Visibility = visibilidade;
            BtnRepasseCobrancaVisualizar.Visibility = visibilidade;
            BtnAcompanharRepasses.Visibility = visibilidade;
        }

        private async Task<bool> ExigirAdministradorRepasseAsync()
        {
            if (!_administradorRepasse)
            {
                MessageBox.Show("Somente administradores podem configurar ou solicitar repasses.", "Acesso negado", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            try
            {
                await new Imob.Services.RepasseService(HttpClientFixo).VerificarAdministradorAsync();
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException || ex is InvalidOperationException)
            {
                _administradorRepasse = false;
                _permissaoRepasseVerificada = false;
                MessageBox.Show("Não foi possível confirmar a permissão de administrador: " + ex.Message, "Repasses", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private bool PodeSalvarRepasse(ConfiguracaoRepasseTela configuracao)
        {
            if (!_permissaoRepasseVerificada)
            {
                MessageBox.Show("A permissão de repasse não foi verificada. Feche e reabra o formulário para tentar novamente, evitando perda das configurações.", "Repasses", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (!_administradorRepasse && (configuracao.Automatico || configuracao.Conta1 != null || configuracao.Conta2 != null))
            {
                MessageBox.Show("Esta operação envolve configurações de repasse e exige um administrador.", "Acesso negado", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }

        private static bool ConfirmarProprietarioRepasse(ConfiguracaoRepasseTela configuracao, int? proprietarioId)
        {
            return configuracao.Conta1 == null || !configuracao.ProprietarioRevisadoId.HasValue || configuracao.ProprietarioRevisadoId == proprietarioId ||
                MessageBox.Show("O proprietário mudou, mas o primeiro destinatário de repasse foi mantido. Revise os dados em Configurar repasses. Deseja salvar mesmo assim?", "Revisar destinatário", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }

        private async Task<ContaRepasse> ObterDadosRepasseAsync(HttpClient client, int id, bool contrato)
        {
            try
            {
                return await new Imob.Services.RepasseService(client).DadosProprietarioAsync(id, contrato);
            }
            catch (Imob.Services.RepasseApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized || ex.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException || ex is InvalidOperationException)
            {
                MessageBox.Show("Não foi possível consultar os dados do proprietário: " + ex.Message + "\nPreencha os dados manualmente.", "Repasses", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
        }

        private async Task<bool> ConfigurarRepasseAsync(ConfiguracaoRepasseTela configuracao, int? id, bool contrato)
        {
            if (!await ExigirAdministradorRepasseAsync()) return false;
            try
            {
                ContaRepasse dados = null;
                if (configuracao.Conta1 == null && id.HasValue)
                    dados = await ObterDadosRepasseAsync(HttpClientFixo, id.Value, contrato);
                var janela = new Imob.Views.Modals.ConfiguracaoRepasseWindow(false, configuracao.Automatico, configuracao.Conta1, configuracao.Conta2, dados) { Owner = this };
                if (janela.ShowDialog() == true)
                {
                    configuracao.Automatico = janela.Automatico;
                    configuracao.Conta1 = janela.Conta1;
                    configuracao.Conta2 = janela.Conta2;
                    return true;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException || ex is InvalidOperationException)
            {
                MessageBox.Show("Não foi possível configurar o repasse: " + ex.Message, "Repasses", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return false;
        }

        private async void BtnRepasseContratoCriar_Click(object sender, RoutedEventArgs e)
        {
            if (ComboContratoProprietarioCriar.SelectedItem is not ClienteDAO proprietario)
            {
                MessageBox.Show("Selecione o proprietário antes de configurar o repasse.", "Repasses", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (await ConfigurarRepasseAsync(_repasseContratoCriar, proprietario.Id, false))
                _repasseContratoCriar.ProprietarioRevisadoId = proprietario.Id;
        }

        private async void BtnRepasseContratoVisualizar_Click(object sender, RoutedEventArgs e)
        {
            if (!_idContratoVisualizado.HasValue) return;
            var proprietario = ComboContratoProprietarioVisualizar.SelectedItem as ClienteDAO;
            var mesmoProprietario = proprietario?.Id == _proprietarioContratoVisualizado;
            if (await ConfigurarRepasseAsync(_repasseContratoVisualizar, mesmoProprietario ? _idContratoVisualizado : proprietario?.Id, mesmoProprietario))
                _repasseContratoVisualizar.ProprietarioRevisadoId = proprietario?.Id;
        }

        private async void BtnRepasseCobrancaCriar_Click(object sender, RoutedEventArgs e)
        {
            var contrato = ComboCobrancaContratoCriar.SelectedItem as ContratoDAO;
            await ConfigurarRepasseAsync(_repasseCobrancaCriar, contrato?.Id, true);
        }

        private async void BtnRepasseCobrancaVisualizar_Click(object sender, RoutedEventArgs e)
        {
            var contrato = ComboCobrancaContratoVisualizar.SelectedItem as ContratoDAO;
            await ConfigurarRepasseAsync(_repasseCobrancaVisualizar, contrato?.Id, true);
        }

        private async void BtnAcompanharRepasses_Click(object sender, RoutedEventArgs e)
        {
            if (!await ExigirAdministradorRepasseAsync()) return;
            if (CobrancaModalOverlayVisualizar.Tag is not int id) return;
            try
            {
                var cobranca = await CobrancaDAO.GetCobrancaPorId(id, HttpClientFixo);
                if (cobranca == null) throw new InvalidOperationException("Cobrança não encontrada.");
                if (cobranca.Contrato == null && CobrancasDataGrid.SelectedItem is CobrancaDAO selecionada && selecionada.Id == id)
                    cobranca.Contrato = selecionada.Contrato;
                new Imob.Views.Modals.RepasseWindow(cobranca, HttpClientFixo, true, SolicitarRepasseManualAsync) { Owner = this }.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao acompanhar repasses: " + ex.Message, "Repasses", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task SolicitarRepasseManualAsync(CobrancaDAO cobranca, HttpClient client)
        {
            if (!await ExigirAdministradorRepasseAsync()) return;
            ContaRepasse dados = null;
            if (cobranca.ContaRepasse1 == null && cobranca.Contrato?.Id > 0)
                dados = await ObterDadosRepasseAsync(client, cobranca.Contrato.Id, true);
            var editor = new Imob.Views.Modals.ConfiguracaoRepasseWindow(true, false, cobranca.ContaRepasse1, cobranca.ContaRepasse2, dados) { Owner = this };
            if (editor.ShowDialog() != true) return;
            static string Descrever(ContaRepasse conta, int numero)
            {
                if (conta == null) return $"Destinatário {numero}: não informado";
                var destino = conta.Modalidade == "PIX_CHAVE" ? $"{conta.TipoChavePix}: {conta.ChavePix}" : $"{conta.NomeTitular}, CPF/CNPJ {conta.CpfCnpjTitular}, nascimento {conta.DataNascimentoTitular?.ToString("dd/MM/yyyy") ?? "não informado"}, banco {conta.CodigoBanco}, agência {conta.Agencia}, conta {conta.Conta}-{conta.DigitoConta} ({conta.TipoConta})";
                var valor = conta.TipoValor == "FIXO" ? $"R$ {conta.Valor:N2}" : $"{conta.Valor:N4}% do líquido";
                return $"Destinatário {numero}: {conta.Modalidade}, {destino}, {valor}";
            }
            var detalhes = Descrever(editor.Conta1, 1) + "\n" + Descrever(editor.Conta2, 2);
            if (MessageBox.Show($"Revise os dados antes de solicitar o repasse:\n\n{detalhes}\n\nO aceite não significa transferência concluída. A API exige webhook de recebimento processado e valor líquido disponível. Confirmar?", "Confirmar repasse manual", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            await new Imob.Services.RepasseService(client).ManualAsync(cobranca.Id, editor.Conta1, editor.Conta2);
            MessageBox.Show("Pedido registrado para processamento (202). Isso não significa que a transferência foi concluída; acompanhe cada destinatário.", "Repasses", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void BtnAdicionarCobranca_Click(object sender, RoutedEventArgs e)
        {
            await AtualizarPermissaoRepasseAsync();
            await CarregarCombosCobrancaCriarAsync();
            CobrancaModalOverlayCriar.Visibility = Visibility.Visible;
        }

        private async Task CarregarCombosCobrancaCriarAsync()
        {
            try
            {
                var contratosTask = ContratoDAO.GetContratos(HttpClientFixo);
                var tiposCobrancaTask = TipoCobrancaDAO.GetTiposCobranca(HttpClientFixo);

                await Task.WhenAll(contratosTask, tiposCobrancaTask);

                ComboCobrancaContratoCriar.DisplayMemberPath = "Nome";
                ComboCobrancaContratoCriar.SelectedValuePath = "Id";
                ComboCobrancaContratoCriar.ItemsSource = contratosTask.Result;

                ComboTipoCobrancaCriar.DisplayMemberPath = "Nome";
                ComboTipoCobrancaCriar.SelectedValuePath = "Id";
                ComboTipoCobrancaCriar.ItemsSource = tiposCobrancaTask.Result;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar dados da cobrança: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task CarregarCombosCobrancaVisualizarAsync()
        {
            try
            {
                var contratosTask = ContratoDAO.GetContratos(HttpClientFixo);
                var tiposCobrancaTask = TipoCobrancaDAO.GetTiposCobranca(HttpClientFixo);

                await Task.WhenAll(contratosTask, tiposCobrancaTask);

                ComboCobrancaContratoVisualizar.DisplayMemberPath = "Nome";
                ComboCobrancaContratoVisualizar.SelectedValuePath = "Id";
                ComboCobrancaContratoVisualizar.ItemsSource = contratosTask.Result;

                ComboTipoCobrancaVisualizar.DisplayMemberPath = "Nome";
                ComboTipoCobrancaVisualizar.SelectedValuePath = "Id";
                ComboTipoCobrancaVisualizar.ItemsSource = tiposCobrancaTask.Result;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar dados da cobrança: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LimparCamposCobrancaCriar()
        {
            TxtCobrancaNomeCriar.Clear();
            ComboCobrancaContratoCriar.SelectedItem = null;
            ComboTipoCobrancaCriar.SelectedItem = null;
            TxtCobrancaValorCriar.Clear();
            DpCobrancaVencimentoCriar.SelectedDate = null;
            _repasseCobrancaCriar = new ConfiguracaoRepasseTela();
            ChkCobrancaComprovanteEnviadoCriar.IsChecked = false;
        }

        private void BtnFecharModalCobrancaCriar_Click(object sender, RoutedEventArgs e)
        {
            LimparCamposCobrancaCriar();
            CobrancaModalOverlayCriar.Visibility = Visibility.Hidden;
        }

        private void InformarCriacaoPendente(Imob.Services.CriacaoPendenteException erro)
        {
            MessageBox.Show(this, erro.Message, "Criação não confirmada", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (!erro.PodeLiberar) return;
            if (MessageBox.Show(this, "Somente após consultar os registros e confirmar que a tentativa anterior terminou, você pode liberar uma nova criação. Isso não apaga nem verifica nenhum registro na API. Liberar a tentativa pendente?", "Conciliação manual", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            try
            {
                Imob.Services.CriacaoIdempotente.LiberarAposConferencia(erro);
                MessageBox.Show(this, "Tentativa liberada. Nenhuma nova criação foi enviada.", "Conciliação manual", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is JsonException)
            {
                MessageBox.Show(this, "Não foi possível liberar a tentativa: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnSalvarCobrancaCriar_Click(object sender, RoutedEventArgs e)
        {
            string nomeCobranca = TxtCobrancaNomeCriar.Text;
            ContratoDAO contratoSelecionado = ComboCobrancaContratoCriar.SelectedItem as ContratoDAO;
            TipoCobrancaDAO tipoCobrancaSelecionado = ComboTipoCobrancaCriar.SelectedItem as TipoCobrancaDAO;
            DateTime? vencimento = DpCobrancaVencimentoCriar.SelectedDate;
            var valorTexto = TxtCobrancaValorCriar.Text;

            if (!_validacaoCobrancaCriar.Validar())
            {
                MessageBox.Show("Por favor, preencha todos os campos obrigatórios. (*)", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (!PodeSalvarRepasse(_repasseCobrancaCriar)) return;

            if (string.IsNullOrEmpty(nomeCobranca) ||
                contratoSelecionado == null ||
                tipoCobrancaSelecionado == null ||
                vencimento == null)
            {
                MessageBox.Show("Por favor, preencha todos os campos obrigatórios.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!double.TryParse(valorTexto, NumberStyles.Number, CultureInfo.CurrentCulture, out var valor))
            {
                MessageBox.Show("Valor da cobrança inválido. Utilize apenas números.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            CobrancaDTO cobranca = new CobrancaDTO
            {
                Nome = nomeCobranca,
                Cadastrador = new UsuarioDAO { Id = UsuarioLogado.Id },
                Contrato = contratoSelecionado,
                TipoCobranca = tipoCobrancaSelecionado,
                Valor = valor,
                Vencimento = vencimento,
                RepasseAutomatico = _administradorRepasse && _repasseCobrancaCriar.Automatico,
                ContaRepasse1 = _administradorRepasse ? _repasseCobrancaCriar.Conta1 : null,
                ContaRepasse2 = _administradorRepasse ? _repasseCobrancaCriar.Conta2 : null,
                ComprovanteEnviado = ChkCobrancaComprovanteEnviadoCriar.IsChecked == true
            };

            Imob.Services.ResultadoCriacao resultado;
            BtnSalvarCobrancaCriar.IsEnabled = false;
            BtnFecharModalCobrancaCriar.IsEnabled = false;
            try
            {
                resultado = await cobranca.CadastrarCobranca(HttpClientFixo);
            }
            catch (Imob.Services.CriacaoPendenteException ex)
            {
                InformarCriacaoPendente(ex);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao cadastrar cobrança: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            finally
            {
                BtnSalvarCobrancaCriar.IsEnabled = true;
                BtnFecharModalCobrancaCriar.IsEnabled = true;
            }

            MessageBox.Show(resultado.Aviso ?? "Cobrança cadastrada com sucesso!", resultado.Aviso == null ? "Sucesso" : "Atenção", MessageBoxButton.OK, resultado.Aviso == null ? MessageBoxImage.Information : MessageBoxImage.Warning);
            LimparCamposCobrancaCriar();
            CobrancaModalOverlayCriar.Visibility = Visibility.Hidden;
            await AdicionarItensGridCobrancas();
        }

        private async void BtnVisualizarCobranca_Click(object sender, RoutedEventArgs e)
        {
            if (CobrancasDataGrid.SelectedItem is not CobrancaDAO cobrancaSelecionadaGrid)
            {
                MessageBox.Show("Selecione uma cobrança para visualizar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                await AtualizarPermissaoRepasseAsync();
                var cobrancaSelecionada = await CobrancaDAO.GetCobrancaPorId(cobrancaSelecionadaGrid.Id, HttpClientFixo);
                if (cobrancaSelecionada == null)
                {
                    MessageBox.Show("Cobrança não encontrada.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                await CarregarCombosCobrancaVisualizarAsync();

                var contratoCobranca = cobrancaSelecionada.Contrato ?? cobrancaSelecionadaGrid.Contrato;
                var tipoCobranca = cobrancaSelecionada.TipoCobranca ?? cobrancaSelecionadaGrid.TipoCobranca;

                TxtCobrancaNomeVisualizar.Text = cobrancaSelecionada.Nome;
                ComboCobrancaContratoVisualizar.SelectedValue = contratoCobranca?.Id;
                ComboTipoCobrancaVisualizar.SelectedValue = tipoCobranca?.Id;
                if (ComboCobrancaContratoVisualizar.SelectedItem == null) ComboCobrancaContratoVisualizar.Text = contratoCobranca?.Nome;
                if (ComboTipoCobrancaVisualizar.SelectedItem == null) ComboTipoCobrancaVisualizar.Text = tipoCobranca?.Nome;

                TxtCobrancaValorVisualizar.Text = cobrancaSelecionada.Valor.ToString(CultureInfo.CurrentCulture);
                DpCobrancaVencimentoVisualizar.SelectedDate = cobrancaSelecionada.Vencimento;
                _repasseCobrancaVisualizar = new ConfiguracaoRepasseTela { Automatico = cobrancaSelecionada.RepasseAutomatico, Conta1 = cobrancaSelecionada.ContaRepasse1, Conta2 = cobrancaSelecionada.ContaRepasse2 };
                ChkCobrancaComprovanteEnviadoVisualizar.IsChecked = cobrancaSelecionada.ComprovanteEnviado;

                TxtCobrancaStatusVisualizar.Text = cobrancaSelecionada.Status;
                TxtCobrancaNossoNumeroVisualizar.Text = cobrancaSelecionada.NossoNumero;
                TxtCobrancaValorLiquidoVisualizar.Text = cobrancaSelecionada.valorLiquido.ToString(CultureInfo.CurrentCulture);
                TxtCobrancaLinkBoletoVisualizar.Text = cobrancaSelecionada.LinkBoleto;

                if (!cobrancaSelecionada.SincronizadoAsaas)
                {
                    TxtCobrancaErroAsaasVisualizar.Text = "Falha na sincronização com o Asaas: " + cobrancaSelecionada.ErroSincronizacaoAsaas;
                    TxtCobrancaErroAsaasVisualizar.Visibility = Visibility.Visible;
                }
                else
                {
                    TxtCobrancaErroAsaasVisualizar.Visibility = Visibility.Collapsed;
                }

                CobrancaModalOverlayVisualizar.Tag = cobrancaSelecionada.Id;
                CobrancaModalOverlayVisualizar.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar cobrança: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnFecharModalCobrancaVisualizar_Click(object sender, RoutedEventArgs e)
        {
            CobrancaModalOverlayVisualizar.Visibility = Visibility.Hidden;
        }

        private async void BtnSalvarCobrancaVisualizar_Click(object sender, RoutedEventArgs e)
        {
            if (CobrancaModalOverlayVisualizar.Tag is not int id)
            {
                MessageBox.Show("Nenhuma cobrança selecionada.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            string nomeCobranca = TxtCobrancaNomeVisualizar.Text;
            ContratoDAO contratoSelecionado = ComboCobrancaContratoVisualizar.SelectedItem as ContratoDAO;
            TipoCobrancaDAO tipoCobrancaSelecionado = ComboTipoCobrancaVisualizar.SelectedItem as TipoCobrancaDAO;
            DateTime? vencimento = DpCobrancaVencimentoVisualizar.SelectedDate;
            var valorTexto = TxtCobrancaValorVisualizar.Text;

            if (!_validacaoCobrancaEditar.Validar())
            {
                MessageBox.Show("Por favor, preencha todos os campos obrigatórios. (*)", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (!PodeSalvarRepasse(_repasseCobrancaVisualizar)) return;

            if (string.IsNullOrEmpty(nomeCobranca) ||
                contratoSelecionado == null ||
                tipoCobrancaSelecionado == null ||
                vencimento == null)
            {
                MessageBox.Show("Por favor, preencha todos os campos obrigatórios.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!double.TryParse(valorTexto, NumberStyles.Number, CultureInfo.CurrentCulture, out var valor))
            {
                MessageBox.Show("Valor da cobrança inválido. Utilize apenas números.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            CobrancaDTO cobranca = new CobrancaDTO
            {
                Id = id,
                Nome = nomeCobranca,
                Contrato = contratoSelecionado,
                TipoCobranca = tipoCobrancaSelecionado,
                Valor = valor,
                Vencimento = vencimento,
                RepasseAutomatico = _administradorRepasse && _repasseCobrancaVisualizar.Automatico,
                ContaRepasse1 = _administradorRepasse ? _repasseCobrancaVisualizar.Conta1 : null,
                ContaRepasse2 = _administradorRepasse ? _repasseCobrancaVisualizar.Conta2 : null,
                ComprovanteEnviado = ChkCobrancaComprovanteEnviadoVisualizar.IsChecked == true
            };

            try
            {
                await cobranca.AtualizarCobranca(id, HttpClientFixo);

                MessageBox.Show("Cobrança atualizada com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

                CobrancaModalOverlayVisualizar.Visibility = Visibility.Hidden;

                await AdicionarItensGridCobrancas();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao atualizar cobrança: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnRetentarSincronizacaoCobranca_Click(object sender, RoutedEventArgs e)
        {
            if (CobrancaModalOverlayVisualizar.Tag is not int id)
            {
                MessageBox.Show("Nenhuma cobrança selecionada.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                var cobrancaDto = new CobrancaDTO();
                await cobrancaDto.RetentarSincronizacaoAsaas(id, HttpClientFixo);

                MessageBox.Show("Sincronização com o Asaas realizada com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

                var cobrancaAtualizada = await CobrancaDAO.GetCobrancaPorId(id, HttpClientFixo);
                if (cobrancaAtualizada != null)
                {
                    TxtCobrancaStatusVisualizar.Text = cobrancaAtualizada.Status;
                    TxtCobrancaNossoNumeroVisualizar.Text = cobrancaAtualizada.NossoNumero;
                    TxtCobrancaValorLiquidoVisualizar.Text = cobrancaAtualizada.valorLiquido.ToString(CultureInfo.CurrentCulture);
                    TxtCobrancaLinkBoletoVisualizar.Text = cobrancaAtualizada.LinkBoleto;

                    if (!cobrancaAtualizada.SincronizadoAsaas)
                    {
                        TxtCobrancaErroAsaasVisualizar.Text = "Falha na sincronização com o Asaas: " + cobrancaAtualizada.ErroSincronizacaoAsaas;
                        TxtCobrancaErroAsaasVisualizar.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        TxtCobrancaErroAsaasVisualizar.Visibility = Visibility.Collapsed;
                    }
                }

                await AdicionarItensGridCobrancas();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao retentar sincronização: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnInativarCobranca_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show("Tem certeza que deseja inativar?", "Inativar", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            var id = 0;
            if (sender is Button button && button.CommandParameter is int idParam)
            {
                id = idParam;
            }
            else if (CobrancasDataGrid.SelectedItem is CobrancaDAO cobranca)
            {
                id = cobranca.Id;
            }

            if (id == 0)
            {
                MessageBox.Show("Selecione uma cobrança para inativar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var cobrancaDto = new CobrancaDTO();
                await cobrancaDto.InativarCobranca(id, HttpClientFixo);
                MessageBox.Show("Cobrança inativada com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                await AdicionarItensGridCobrancas();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao inativar cobrança: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CobrancaSelecao_Changed(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox checkBox && checkBox.DataContext is CobrancaDAO cobranca)
            {
                cobranca.Selecionada = checkBox.IsChecked == true;
                AtualizarAcaoInativacaoCobrancasEmLote();
            }
        }

        private void AtualizarAcaoInativacaoCobrancasEmLote()
        {
            var quantidadeSelecionada = CobrancasDataGrid.Items.OfType<CobrancaDAO>().Count(cobranca => cobranca.Selecionada);
            BtnInativarCobrancasSelecionadas.Content = $"Inativar selecionadas ({quantidadeSelecionada})";
            BtnInativarCobrancasSelecionadas.Visibility = quantidadeSelecionada > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void BtnInativarCobrancasSelecionadas_Click(object sender, RoutedEventArgs e)
        {
            var ids = CobrancasDataGrid.Items.OfType<CobrancaDAO>()
                .Where(cobranca => cobranca.Selecionada)
                .Select(cobranca => cobranca.Id)
                .ToList();

            if (ids.Count == 0)
            {
                AtualizarAcaoInativacaoCobrancasEmLote();
                return;
            }

            var confirmacao = MessageBox.Show(
                $"Tem certeza que deseja inativar {ids.Count} cobrança(s) selecionada(s)?",
                "Inativar cobranças",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirmacao != MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                var cobrancaDto = new CobrancaDTO();
                var resultados = await cobrancaDto.InativarCobrancasEmLote(ids, HttpClientFixo);
                var quantidadeInativada = resultados.Count(resultado => resultado.Inativada);
                var falhas = resultados
                    .Where(resultado => !resultado.Inativada || resultado.SincronizadoAsaas == false)
                    .ToList();

                await AdicionarItensGridCobrancas();

                var mensagem = $"Processamento concluído: {quantidadeInativada} de {ids.Count} cobrança(s) inativada(s).";
                if (resultados.Count != ids.Count)
                {
                    mensagem += $" A API retornou {resultados.Count} de {ids.Count} resultado(s).";
                }

                if (falhas.Count > 0)
                {
                    mensagem += Environment.NewLine + Environment.NewLine + string.Join(
                        Environment.NewLine,
                        falhas.Select(resultado =>
                        {
                            var status = resultado.Inativada ? "inativada localmente, mas sem sincronização no Asaas" : "não inativada";
                            var detalhe = resultado.Detalhes ?? resultado.Mensagem;
                            return $"Cobrança {resultado.Id}: {status}.{(string.IsNullOrWhiteSpace(detalhe) ? string.Empty : " " + detalhe)}";
                        }));
                }

                var houveFalha = falhas.Count > 0 || resultados.Count != ids.Count;
                MessageBox.Show(
                    mensagem,
                    houveFalha ? "Inativação parcial" : "Sucesso",
                    MessageBoxButton.OK,
                    houveFalha ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao inativar cobranças em lote: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnAdicionarContrato_Click(object sender, RoutedEventArgs e)
        {
            await AtualizarPermissaoRepasseAsync();
            await CarregarCombosContratoCriarAsync();
            ContratoModalOverlayCriar.Visibility = Visibility.Visible;
        }

        private async Task CarregarCombosContratoCriarAsync()
        {
            try
            {
                var tiposContratoTask = TipoContratoDAO.GetTiposContrato(HttpClientFixo);
                var modalidadesContratoTask = ModalidadeContratoDAO.GetModalidadesContrato(HttpClientFixo);
                var objetosContratoTask = ObjetoContratoDAO.GetObjetosContrato(HttpClientFixo);
                var proprietariosTask = ClienteDAO.GetProprietarios(HttpClientFixo);
                var locatariosTask = ClienteDAO.GetLocatários(HttpClientFixo);
                var fiadoresTask = ClienteDAO.GetFiadores(HttpClientFixo);
                var imoveisTask = ImovelDAO.GetImoveis(HttpClientFixo);

                await Task.WhenAll(
                    tiposContratoTask,
                    modalidadesContratoTask,
                    objetosContratoTask,
                    proprietariosTask,
                    locatariosTask,
                    fiadoresTask,
                    imoveisTask);

                ComboTipoContratoCriar.DisplayMemberPath = "Nome";
                ComboTipoContratoCriar.SelectedValuePath = "Id";
                ComboTipoContratoCriar.ItemsSource = tiposContratoTask.Result;

                ComboModalidadeContratoCriar.DisplayMemberPath = "Nome";
                ComboModalidadeContratoCriar.SelectedValuePath = "Id";
                ComboModalidadeContratoCriar.ItemsSource = modalidadesContratoTask.Result;

                ComboObjetoContratoCriar.DisplayMemberPath = "Nome";
                ComboObjetoContratoCriar.SelectedValuePath = "Id";
                ComboObjetoContratoCriar.ItemsSource = objetosContratoTask.Result;

                _proprietariosContratoCriar = proprietariosTask.Result?.ToList() ?? new List<ClienteDAO>();
                _imoveisContratoCriar = imoveisTask.Result?.ToList() ?? new List<ImovelDAO>();
                _locatariosContratoCriar = locatariosTask.Result?.ToList() ?? new List<ClienteDAO>();

                ComboContratoProprietarioCriar.DisplayMemberPath = "Nome";
                ComboContratoProprietarioCriar.SelectedValuePath = "Id";
                ComboContratoProprietarioCriar.ItemsSource = _proprietariosContratoCriar;

                ComboContratoImovelCriar.DisplayMemberPath = "Logradouro";
                ComboContratoImovelCriar.SelectedValuePath = "Id";
                ComboContratoImovelCriar.ItemsSource = _imoveisContratoCriar;

                ComboContratoContratante1Criar.DisplayMemberPath = "Nome";
                ComboContratoContratante1Criar.SelectedValuePath = "Id";
                ComboContratoContratante1Criar.ItemsSource = _locatariosContratoCriar;

                ComboContratoContratante2Criar.DisplayMemberPath = "Nome";
                ComboContratoContratante2Criar.SelectedValuePath = "Id";
                ComboContratoContratante2Criar.ItemsSource = _locatariosContratoCriar;

                ComboContratoContratante3Criar.DisplayMemberPath = "Nome";
                ComboContratoContratante3Criar.SelectedValuePath = "Id";
                ComboContratoContratante3Criar.ItemsSource = _locatariosContratoCriar;

                ComboContratoContratante4Criar.DisplayMemberPath = "Nome";
                ComboContratoContratante4Criar.SelectedValuePath = "Id";
                ComboContratoContratante4Criar.ItemsSource = _locatariosContratoCriar;

                _fiadoresContratoCriar = fiadoresTask.Result?.ToList() ?? new List<ClienteDAO>();

                ComboContratoFiadorCriar.DisplayMemberPath = "Nome";
                ComboContratoFiadorCriar.SelectedValuePath = "Id";
                ComboContratoFiadorCriar.ItemsSource = _fiadoresContratoCriar;

                ComboContratoFiador2Criar.DisplayMemberPath = "Nome";
                ComboContratoFiador2Criar.SelectedValuePath = "Id";
                ComboContratoFiador2Criar.ItemsSource = _fiadoresContratoCriar;

                AtualizarPermissoesModalidadeCriar();
                AtualizarFiltroFiadoresCriar();
                AtualizarFiltroProprietarioImovelCriar(true);
                AtualizarFiltroContratantesCriar();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar dados do contrato: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task CarregarCombosContratoEditarAsync()
        {
            try
            {
                var tiposContratoTask = TipoContratoDAO.GetTiposContrato(HttpClientFixo);
                var modalidadesContratoTask = ModalidadeContratoDAO.GetModalidadesContrato(HttpClientFixo);
                var objetosContratoTask = ObjetoContratoDAO.GetObjetosContrato(HttpClientFixo);
                var proprietariosTask = ClienteDAO.GetProprietarios(HttpClientFixo);
                var locatariosTask = ClienteDAO.GetLocatários(HttpClientFixo);
                var fiadoresTask = ClienteDAO.GetFiadores(HttpClientFixo);
                var imoveisTask = ImovelDAO.GetImoveis(HttpClientFixo);

                await Task.WhenAll(
                    tiposContratoTask,
                    modalidadesContratoTask,
                    objetosContratoTask,
                    proprietariosTask,
                    locatariosTask,
                    fiadoresTask,
                    imoveisTask);

                ComboTipoContratoVisualizar.DisplayMemberPath = "Nome";
                ComboTipoContratoVisualizar.SelectedValuePath = "Id";
                ComboTipoContratoVisualizar.ItemsSource = tiposContratoTask.Result;

                ComboModalidadeContratoVisualizar.DisplayMemberPath = "Nome";
                ComboModalidadeContratoVisualizar.SelectedValuePath = "Id";
                ComboModalidadeContratoVisualizar.ItemsSource = modalidadesContratoTask.Result;

                ComboObjetoContratoVisualizar.DisplayMemberPath = "Nome";
                ComboObjetoContratoVisualizar.SelectedValuePath = "Id";
                ComboObjetoContratoVisualizar.ItemsSource = objetosContratoTask.Result;

                _proprietariosContratoVisualizar = proprietariosTask.Result?.ToList() ?? new List<ClienteDAO>();
                _imoveisContratoVisualizar = imoveisTask.Result?.ToList() ?? new List<ImovelDAO>();
                _locatariosContratoVisualizar = locatariosTask.Result?.ToList() ?? new List<ClienteDAO>();

                ComboContratoProprietarioVisualizar.DisplayMemberPath = "Nome";
                ComboContratoProprietarioVisualizar.SelectedValuePath = "Id";
                ComboContratoProprietarioVisualizar.ItemsSource = _proprietariosContratoVisualizar;

                ComboContratoImovelVisualizar.DisplayMemberPath = "Logradouro";
                ComboContratoImovelVisualizar.SelectedValuePath = "Id";
                ComboContratoImovelVisualizar.ItemsSource = _imoveisContratoVisualizar;

                ComboContratoContratante1Visualizar.DisplayMemberPath = "Nome";
                ComboContratoContratante1Visualizar.SelectedValuePath = "Id";
                ComboContratoContratante1Visualizar.ItemsSource = _locatariosContratoVisualizar;

                ComboContratoContratante2Visualizar.DisplayMemberPath = "Nome";
                ComboContratoContratante2Visualizar.SelectedValuePath = "Id";
                ComboContratoContratante2Visualizar.ItemsSource = _locatariosContratoVisualizar;

                ComboContratoContratante3Visualizar.DisplayMemberPath = "Nome";
                ComboContratoContratante3Visualizar.SelectedValuePath = "Id";
                ComboContratoContratante3Visualizar.ItemsSource = _locatariosContratoVisualizar;

                ComboContratoContratante4Visualizar.DisplayMemberPath = "Nome";
                ComboContratoContratante4Visualizar.SelectedValuePath = "Id";
                ComboContratoContratante4Visualizar.ItemsSource = _locatariosContratoVisualizar;

                ComboContratoFiadorVisualizar.DisplayMemberPath = "Nome";
                ComboContratoFiadorVisualizar.SelectedValuePath = "Id";
                ComboContratoFiadorVisualizar.ItemsSource = fiadoresTask.Result;

                var comboContratoFiador2Visualizar = ObterComboContratoFiador2Visualizar();
                if (comboContratoFiador2Visualizar != null)
                {
                    comboContratoFiador2Visualizar.DisplayMemberPath = "Nome";
                    comboContratoFiador2Visualizar.SelectedValuePath = "Id";
                    comboContratoFiador2Visualizar.ItemsSource = fiadoresTask.Result;
                }

                AtualizarPermissoesModalidadeVisualizar();
                AtualizarFiltroProprietarioImovelVisualizar(true);
                AtualizarFiltroContratantesVisualizar();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar dados do contrato: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnFecharModalContratosCriar_Click(object sender, RoutedEventArgs e)
        {
            ContratoModalOverlayCriar.Visibility = Visibility.Hidden;
            _repasseContratoCriar = new ConfiguracaoRepasseTela();

            TxtContratoNomeCriar.Clear();
            TxtContratoPrazoMesesCriar.Clear();
            TxtContratoPropostaSegFiancaCriar.Clear();
            TxtContratoApoliceSegFiancaCriar.Clear();

            DpContratoDataInicioCriar.SelectedDate = null;
            DpContratoVencimentoCriar.Text = string.Empty;

            ComboTipoContratoCriar.SelectedItem = null;
            ComboModalidadeContratoCriar.SelectedItem = null;
            ComboObjetoContratoCriar.SelectedItem = null;
            ComboContratoProprietarioCriar.SelectedItem = null;
            ComboContratoImovelCriar.SelectedItem = null;
            ComboContratoContratante1Criar.SelectedItem = null;
            ComboContratoContratante2Criar.SelectedItem = null;
            ComboContratoContratante3Criar.SelectedItem = null;
            ComboContratoContratante4Criar.SelectedItem = null;
            ComboContratoFiadorCriar.SelectedItem = null;
            ComboContratoFiador2Criar.SelectedItem = null;

            AtualizarPermissoesModalidadeCriar();
            AtualizarFiltroProprietarioImovelCriar(true);
            AtualizarFiltroContratantesCriar();
            AtualizarFiltroFiadoresCriar();
        }

        private void SearchBarContratos_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Enter || ContratosDataGrid.ItemsSource == null)
            {
                return;
            }

            var texto = SearchBarContratos.Text?.ToLower() ?? string.Empty;

            foreach (var it in ContratosDataGrid.ItemsSource)
            {
                if (it is ContratoDAO contrato)
                {
                    var corresponde = string.IsNullOrWhiteSpace(texto) ||
                                     (contrato.Nome?.ToLower().Contains(texto) ?? false) ||
                                     (contrato.NomeTipoContrato?.ToLower().Contains(texto) ?? false) ||
                                     (contrato.NomeProprietario?.ToLower().Contains(texto) ?? false) ||
                                     (contrato.NomeImovel?.ToLower().Contains(texto) ?? false);

                    var row = ContratosDataGrid.ItemContainerGenerator.ContainerFromItem(it) as DataGridRow;
                    if (row != null)
                    {
                        row.Visibility = corresponde ? Visibility.Visible : Visibility.Collapsed;
                    }
                }
            }
        }

        private void SearchBarCobrancas_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Enter || CobrancasDataGrid.ItemsSource == null)
            {
                return;
            }

            var texto = SearchBarCobrancas.Text?.ToLower() ?? string.Empty;

            foreach (var it in CobrancasDataGrid.ItemsSource)
            {
                if (it is ContratoDAO contrato)
                {
                    var corresponde = string.IsNullOrWhiteSpace(texto) ||
                                     (contrato.Nome?.ToLower().Contains(texto) ?? false) ||
                                     (contrato.NomeTipoContrato?.ToLower().Contains(texto) ?? false) ||
                                     (contrato.NomeProprietario?.ToLower().Contains(texto) ?? false) ||
                                     (contrato.NomeImovel?.ToLower().Contains(texto) ?? false);

                    var row = CobrancasDataGrid.ItemContainerGenerator.ContainerFromItem(it) as DataGridRow;
                    if (row != null)
                    {
                        row.Visibility = corresponde ? Visibility.Visible : Visibility.Collapsed;
                    }
                }
            }
        }

        private async Task CarregarCombosContratoVisualizarAsync()
        {
            try
            {
                var tiposContratoTask = TipoContratoDAO.GetTiposContrato(HttpClientFixo);
                var modalidadesContratoTask = ModalidadeContratoDAO.GetModalidadesContrato(HttpClientFixo);
                var objetosContratoTask = ObjetoContratoDAO.GetObjetosContrato(HttpClientFixo);
                var proprietariosTask = ClienteDAO.GetProprietarios(HttpClientFixo);
                var locatariosTask = ClienteDAO.GetLocatários(HttpClientFixo);
                var fiadoresTask = ClienteDAO.GetFiadores(HttpClientFixo);
                var imoveisTask = ImovelDAO.GetImoveis(HttpClientFixo);

                await Task.WhenAll(
                    tiposContratoTask,
                    modalidadesContratoTask,
                    objetosContratoTask,
                    proprietariosTask,
                    locatariosTask,
                    fiadoresTask,
                    imoveisTask);

                ComboTipoContratoVisualizar.DisplayMemberPath = "Nome";
                ComboTipoContratoVisualizar.SelectedValuePath = "Id";
                ComboTipoContratoVisualizar.ItemsSource = tiposContratoTask.Result;

                ComboModalidadeContratoVisualizar.DisplayMemberPath = "Nome";
                ComboModalidadeContratoVisualizar.SelectedValuePath = "Id";
                ComboModalidadeContratoVisualizar.ItemsSource = modalidadesContratoTask.Result;

                ComboObjetoContratoVisualizar.DisplayMemberPath = "Nome";
                ComboObjetoContratoVisualizar.SelectedValuePath = "Id";
                ComboObjetoContratoVisualizar.ItemsSource = objetosContratoTask.Result;

                _proprietariosContratoVisualizar = proprietariosTask.Result?.ToList() ?? new List<ClienteDAO>();
                _imoveisContratoVisualizar = imoveisTask.Result?.ToList() ?? new List<ImovelDAO>();
                _locatariosContratoVisualizar = locatariosTask.Result?.ToList() ?? new List<ClienteDAO>();

                ComboContratoProprietarioVisualizar.DisplayMemberPath = "Nome";
                ComboContratoProprietarioVisualizar.SelectedValuePath = "Id";
                ComboContratoProprietarioVisualizar.ItemsSource = _proprietariosContratoVisualizar;

                ComboContratoImovelVisualizar.DisplayMemberPath = "Logradouro";
                ComboContratoImovelVisualizar.SelectedValuePath = "Id";
                ComboContratoImovelVisualizar.ItemsSource = _imoveisContratoVisualizar;

                ComboContratoContratante1Visualizar.DisplayMemberPath = "Nome";
                ComboContratoContratante1Visualizar.SelectedValuePath = "Id";
                ComboContratoContratante1Visualizar.ItemsSource = _locatariosContratoVisualizar;

                ComboContratoContratante2Visualizar.DisplayMemberPath = "Nome";
                ComboContratoContratante2Visualizar.SelectedValuePath = "Id";
                ComboContratoContratante2Visualizar.ItemsSource = _locatariosContratoVisualizar;

                ComboContratoContratante3Visualizar.DisplayMemberPath = "Nome";
                ComboContratoContratante3Visualizar.SelectedValuePath = "Id";
                ComboContratoContratante3Visualizar.ItemsSource = _locatariosContratoVisualizar;

                ComboContratoContratante4Visualizar.DisplayMemberPath = "Nome";
                ComboContratoContratante4Visualizar.SelectedValuePath = "Id";
                ComboContratoContratante4Visualizar.ItemsSource = _locatariosContratoVisualizar;

                ComboContratoFiadorVisualizar.DisplayMemberPath = "Nome";
                ComboContratoFiadorVisualizar.SelectedValuePath = "Id";
                ComboContratoFiadorVisualizar.ItemsSource = fiadoresTask.Result;

                AtualizarPermissoesModalidadeVisualizar();
                AtualizarFiltroProprietarioImovelVisualizar(true);
                AtualizarFiltroContratantesVisualizar();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar dados do contrato para visualização: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void BtnFecharModalContratosVisualizar_Click(object sender, RoutedEventArgs e)
        {
            ContratoModalOverlayVisualizar.Visibility = Visibility.Hidden;
            AtualizarPermissoesModalidadeVisualizar();
            AtualizarFiltroProprietarioImovelVisualizar(true);
            AtualizarFiltroContratantesVisualizar();
        }

        private async void BtnInativarContrato_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show("Tem certeza que deseja inativar?", "Inativar", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            var id = 0;
            if (sender is Button button && button.CommandParameter is int idParam)
            {
                id = idParam;
            }
            else if (ContratosDataGrid.SelectedItem is ContratoDAO contrato)
            {
                id = contrato.Id;
            }

            if (id == 0)
            {
                MessageBox.Show("Selecione um contrato para inativar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var contratoDto = new ContratoDTO();
                await contratoDto.InativarContrato(id, HttpClientFixo);
                MessageBox.Show("Contrato inativado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                await AdicionarItensGridContratos();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao inativar contrato: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnVisualizar_Click(object sender, RoutedEventArgs e)
        {
           ImovelDAO imovelSelecionado = ((ImovelDAO)ImoveisDataGrid.SelectedItem);
            
            List<ClienteDAO> listaClientes = ClienteDAO.GetClientes(HttpClientFixo);

            foreach (ClienteDAO cliente in listaClientes)
            {
                ComboProprietariosEditar.Items.Add(cliente.Nome.ToString());
            }

            List<IntencaoDAO> ListaIntencoes = IntencaoDAO.GetIntencao(HttpClientFixo);

            foreach (IntencaoDAO intencao in ListaIntencoes)
            {
                ComboIntencaoEditar.Items.Add(intencao.Nome.ToString());
            }

            List<TipoImovelDAO> ListaTiposImovel = TipoImovelDAO.GetTipoImovel(HttpClientFixo);
            foreach (TipoImovelDAO tipoImovel in ListaTiposImovel)
            {
                ComboTipoImovelEditar.Items.Add(tipoImovel.Nome.ToString());
            }

            var listaFinalidades = Imob.Models.DAOs.FinalidadeDAO.GetFinalidades(HttpClientFixo);
            foreach (var finalidade in listaFinalidades)
            {
                ComboFinalidadeEditar.Items.Add(finalidade.Nome.ToString());
            }

            ComboProprietariosEditar.SelectedItem = imovelSelecionado.NomeProprietario;
            ComboIntencaoEditar.SelectedItem = imovelSelecionado.NomeIntencao;
            ComboTipoImovelEditar.SelectedItem = imovelSelecionado.NomeTipoImovel;
            ComboFinalidadeEditar.SelectedItem = imovelSelecionado.NomeFinalidade;
            TxtBoxCepEditar.Text = imovelSelecionado.Cep;
            TxtBoxLogradouroEditar.Text = imovelSelecionado.Logradouro;
            TxtBoxNumeroEditar.Text = Convert.ToInt32(imovelSelecionado.Numero).ToString();
            TxtBoxPaisEditar.Text = imovelSelecionado.Pais;
            TxtBoxEstadoEditar.Text = imovelSelecionado.Estado;
            TxtBoxCidadeEditar.Text = imovelSelecionado.Cidade;
            TxtBoxBairroEditar.Text = imovelSelecionado.Bairro;
            TxtBoxMetragemEditar.Text = imovelSelecionado.Metragem.ToString();
            TxtBoxQuartosEditar.Text = imovelSelecionado.Quartos.ToString();
            TxtBoxBanheirosEditar.Text = imovelSelecionado.Banheiros.ToString();
            TxtBoxVagasEditar.Text = imovelSelecionado.Vagas.ToString();
            TxtBoxAndarEditar.Text = imovelSelecionado.Andar.ToString();
            TxtBoxAndaresEditar.Text = imovelSelecionado.Andares.ToString();
            TxtBoxComplementoEditar.Text = imovelSelecionado.Complemento;
            TxtBoxValorVendaEditar.Text = imovelSelecionado.ValorVenda.ToString();
            TxtBoxValorLocacaoEditar.Text = imovelSelecionado.ValorLocacao.ToString();
            TxtBoxCondominioEditar.Text = imovelSelecionado.Condominio?.ToString();
            TxtBoxIptuEditar.Text = imovelSelecionado.Iptu.ToString();
            TxtBoxTaxaIncendioEditar.Text = imovelSelecionado.TaxaIncendio.ToString();
            TxtBoxForoEditar.Text = imovelSelecionado.Foro.ToString();
            TxtBoxObservacoesEditar.Text = imovelSelecionado.Observacao;
            TxtBoxDescricaoEditar.Text = imovelSelecionado.Descricao;
            TxtBoxInscricaoIptuEditar.Text = imovelSelecionado.InscricaoIptu;
            TxtBoxNumeroCbmerjEditar.Text = imovelSelecionado.NumeroCbmerj;
            ImovelModalOverlayEditar.Visibility = Visibility.Visible;

        }

        private async void BtnEditarModalImovel_Click(object sender, RoutedEventArgs e)
        {
            ImovelDAO imovelSelecionado = ((ImovelDAO)ImoveisDataGrid.SelectedItem);
            ImovelDTO imovelAtualizado = new ImovelDTO();
            if (!ValidarImovelObrigatorio(_validacaoImovelEditar, ComboIntencaoEditar, TxtBoxValorVendaEditar, TxtBoxValorLocacaoEditar)) return;

            if (!double.TryParse(TxtBoxMetragemEditar.Text, out double metragem))
            {
                MessageBox.Show("Metragem inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxQuartosEditar.Text, out int quartos))
            {
                MessageBox.Show("Quartos inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxBanheirosEditar.Text, out int banheiros))
            {
                MessageBox.Show("Banheiros inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxVagasEditar.Text, out int vagas))
            {
                MessageBox.Show("Vagas inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxAndarEditar.Text, out int andar))
            {
                MessageBox.Show("Andar inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseInteiroOpcional(TxtBoxAndaresEditar.Text, out int andares))
            {
                MessageBox.Show("Andares inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseDecimalOpcional(TxtBoxValorVendaEditar.Text, out decimal? valorVenda))
            {
                MessageBox.Show("Valor de venda inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseDecimalOpcional(TxtBoxValorLocacaoEditar.Text, out decimal? valorLocacao))
            {
                MessageBox.Show("Valor de locação inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseDecimalOpcional(TxtBoxIptuEditar.Text, out decimal? iptu))
            {
                MessageBox.Show("IPTU inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseDecimalOpcional(TxtBoxTaxaIncendioEditar.Text, out decimal? taxaIncendio))
            {
                MessageBox.Show("Taxa de Incêndio inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseDecimalOpcional(TxtBoxForoEditar.Text, out decimal? foro))
            {
                MessageBox.Show("Foro inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!int.TryParse(TxtBoxNumeroEditar.Text, out int numero))
            {
                MessageBox.Show("Número inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!TryParseDecimalOpcional(TxtBoxCondominioEditar.Text, out decimal? condominio))
            {
                MessageBox.Show("Valor de Condomínio inválido.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            imovelAtualizado.TaxaIncendio = taxaIncendio;
            imovelAtualizado.Foro = foro;
            imovelAtualizado.Iptu = iptu;
            imovelAtualizado.ValorVenda = valorVenda ?? 0;
            imovelAtualizado.ValorLocacao = valorLocacao ?? 0;
            imovelAtualizado.Metragem = Convert.ToDecimal(TxtBoxMetragemEditar.Text);
            imovelAtualizado.Quartos = quartos;
            imovelAtualizado.Banheiros = banheiros;
            imovelAtualizado.Vagas = vagas;
            imovelAtualizado.Andar = andar;
            imovelAtualizado.Andares = andares;
            imovelAtualizado.Descricao = TxtBoxDescricaoEditar.Text;
            imovelAtualizado.Observacao = TxtBoxObservacoesEditar.Text;
            imovelAtualizado.Condominio = condominio;
            imovelAtualizado.Complemento = TxtBoxComplementoEditar.Text;
            imovelAtualizado.Bairro = TxtBoxBairroEditar.Text;
            imovelAtualizado.Cidade = TxtBoxCidadeEditar.Text;
            imovelAtualizado.Estado = TxtBoxEstadoEditar.Text;
            imovelAtualizado.Pais = TxtBoxPaisEditar.Text;
            imovelAtualizado.Numero = Convert.ToInt32(TxtBoxNumeroEditar.Text);
            imovelAtualizado.Logradouro = TxtBoxLogradouroEditar.Text;
            imovelAtualizado.Cep = TxtBoxCepEditar.Text;
            imovelAtualizado.InscricaoIptu = TxtBoxInscricaoIptuEditar.Text;
            imovelAtualizado.NumeroCbmerj = TxtBoxNumeroCbmerjEditar.Text;
            imovelAtualizado.Intencao = IntencaoDAO.GetIdPorNome(ComboIntencaoEditar.Text, HttpClientFixo);
            imovelAtualizado.TipoImovel = TipoImovelDAO.GetIdPorNome(ComboTipoImovelEditar.Text, HttpClientFixo);
            imovelAtualizado.Finalidade = Imob.Models.DAOs.FinalidadeDAO.GetIdPorNome(ComboFinalidadeEditar.Text, HttpClientFixo);
            imovelAtualizado.Proprietario = ClienteDAO.GetIdPorNome(ComboProprietariosEditar.Text, HttpClientFixo);


            try
            {
                await imovelAtualizado.AtualizarImovel(imovelSelecionado.Id, HttpClientFixo);
                MessageBox.Show("Imóvel atualizado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

                ImovelModalOverlayEditar.Visibility = Visibility.Hidden;
                ComboProprietariosEditar.Items.Clear();
                ComboIntencaoEditar.Items.Clear();
                ComboTipoImovelEditar.Items.Clear();
                ComboFinalidadeEditar.Items.Clear();
                await AdicionarItensGridImoveis();

            } catch (Exception ex)
            {
                MessageBox.Show("Erro ao atualizar imóvel: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }

        private void SearchBarFiadores_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                var texto = SearchBarFiadores.Text?.ToLower() ?? string.Empty;
                var itens = FiadoresDataGrid.ItemsSource;

                foreach (var it in itens)
                {
                    var cliente = it as ClienteDAO;
                    if (cliente != null)
                    {
                        var corresponde = string.IsNullOrWhiteSpace(texto) ||
                                         (cliente.Nome?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.CpfCnpj?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.Email?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.Telefone?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.Endereco?.ToLower().Contains(texto) ?? false);
                        var row = FiadoresDataGrid.ItemContainerGenerator.ContainerFromItem(it) as DataGridRow;
                        if (row != null)
                        {
                            row.Visibility = corresponde ? Visibility.Visible : Visibility.Collapsed;
                        }
                    }
                }
            }
        }

        private void SearchBarLocatarios_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                var texto = SearchBarLocatarios.Text?.ToLower() ?? string.Empty;
                var itens = LocatariosDataGrid.ItemsSource;

                foreach (var it in itens)
                {
                    var cliente = it as ClienteDAO;
                    if (cliente != null)
                    {
                        var corresponde = string.IsNullOrWhiteSpace(texto) ||
                                         (cliente.Nome?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.CpfCnpj?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.Email?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.Telefone?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.Endereco?.ToLower().Contains(texto) ?? false);
                        var row = LocatariosDataGrid.ItemContainerGenerator.ContainerFromItem(it) as DataGridRow;
                        if (row != null)
                        {
                            row.Visibility = corresponde ? Visibility.Visible : Visibility.Collapsed;
                        }
                    }
                }
            }
        }

        private void BtnAdicionarFiador_Click(object sender, RoutedEventArgs e)
        {
            FiadorModalOverlayCriar.Visibility = Visibility.Visible;
        }

        private void BtnFecharModalFiadorCriar_Click(object sender, RoutedEventArgs e)
        {
            FiadorModalOverlayCriar.Visibility = Visibility.Hidden;
            TxtFiadorNomeCriar.Clear();
            TxtFiadorCpfCnpjCriar.Clear();
            TxtFiadorIdentidadeCriar.Clear();
            TxtFiadorOrgaoExpedidorCriar.Clear();
            TxtFiadorNacionalidadeCriar.Clear();
            TxtFiadorNaturalidadeCriar.Clear();
            TxtFiadorEstadoCivilCriar.Clear();
            TxtFiadorProfissaoCriar.Clear();
            TxtFiadorEnderecoCriar.Clear();
            TxtFiadorBancoCriar.Clear();
            TxtFiadorAgenciaCriar.Clear();
            TxtFiadorContaCriar.Clear();
            TxtFiadorChavePixCriar.Clear();
            TxtFiadorCodBancoCriar.Clear();
            TxtFiadorEmailCriar.Clear();
            TxtFiadorTelefoneCriar.Clear();
            DpFiadorNascimentoCriar.Text = "";
        }

        private async void BtnSalvarFiadorCriar_Click(object sender, RoutedEventArgs e)
        {
            if (!_validacaoFiadorCriar.Validar()) return;

            DateTime? dataNascimento = null;
            if (!string.IsNullOrWhiteSpace(DpFiadorNascimentoCriar.Text))
            {
                if (!DateTime.TryParse(DpFiadorNascimentoCriar.Text, out var data))
                {
                    MessageBox.Show("Data de nascimento inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                dataNascimento = data;
            }

            int tipoClienteId = TipoClienteDAO.GetIdPorNome("Fiador", HttpClientFixo);
            if (tipoClienteId == 0)
            {
                MessageBox.Show("Tipo de cliente fiador não encontrado.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ClienteDTO cliente = new ClienteDTO
            {
                Nome = TxtFiadorNomeCriar.Text,
                CpfCnpj = TxtFiadorCpfCnpjCriar.Text,
                Identidade = TxtFiadorIdentidadeCriar.Text,
                OrgaoExpedidor = TxtFiadorOrgaoExpedidorCriar.Text,
                Nacionalidade = TxtFiadorNacionalidadeCriar.Text,
                Naturalidade = TxtFiadorNaturalidadeCriar.Text,
                EstadoCivil = TxtFiadorEstadoCivilCriar.Text,
                Profissao = TxtFiadorProfissaoCriar.Text,
                Endereco = TxtFiadorEnderecoCriar.Text,
                NumeroEndereco = TxtFiadorNumeroEnderecoCriar.Text,
                Complemento = TxtFiadorComplementoCriar.Text,
                Bairro = TxtFiadorBairroCriar.Text,
                Cep = TxtFiadorCepCriar.Text,
                Banco = TxtFiadorBancoCriar.Text,
                ChavePix = TxtFiadorChavePixCriar.Text,
                Agencia = TxtFiadorAgenciaCriar.Text,
                Conta = TxtFiadorContaCriar.Text,
                CodBanco = TxtFiadorCodBancoCriar.Text,
                Email = TxtFiadorEmailCriar.Text,
                Telefone = TxtFiadorTelefoneCriar.Text,
                DataNascimento = dataNascimento,
                TipoCliente = new TipoClienteDAO { Id = tipoClienteId },
                Cadastrador = new UsuarioDAO { Id = UsuarioLogado.Id }
            };

            try
            {
                await cliente.CadastrarCliente(HttpClientFixo);
                MessageBox.Show("Fiador cadastrado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

                BtnFecharModalFiadorCriar_Click(sender, e);
                await AdicionarItensGridFiadores();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao cadastrar fiador: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnVisualizarFiador_Click(object sender, RoutedEventArgs e)
        {
            if (FiadoresDataGrid.SelectedItem is not ClienteDAO fiadorSelecionado)
            {
                MessageBox.Show("Selecione um fiador para visualizar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var listaClientes = await Task.Run(() => ClienteDAO.GetClientes(HttpClientFixo));
            var fiadorCompleto = listaClientes?.Find(cliente => cliente.Id == fiadorSelecionado.Id) ?? fiadorSelecionado;

            TxtFiadorNomeEditar.Text = fiadorCompleto.Nome;
            TxtFiadorCpfCnpjEditar.Text = fiadorCompleto.CpfCnpj;
            TxtFiadorIdAsaasEditar.Text = fiadorCompleto.IdClienteAsaas;
            TxtFiadorIdentidadeEditar.Text = fiadorCompleto.Identidade;
            TxtFiadorOrgaoExpedidorEditar.Text = fiadorCompleto.OrgaoExpedidor;
            TxtFiadorNacionalidadeEditar.Text = fiadorCompleto.Nacionalidade;
            TxtFiadorNaturalidadeEditar.Text = fiadorCompleto.Naturalidade;
            TxtFiadorEstadoCivilEditar.Text = fiadorCompleto.EstadoCivil;
            TxtFiadorProfissaoEditar.Text = fiadorCompleto.Profissao;
            TxtFiadorEnderecoEditar.Text = fiadorCompleto.Endereco;
            TxtFiadorNumeroEnderecoEditar.Text = fiadorCompleto.NumeroEndereco;
            TxtFiadorComplementoEditar.Text = fiadorCompleto.Complemento;
            TxtFiadorBairroEditar.Text = fiadorCompleto.Bairro;
            TxtFiadorCepEditar.Text = fiadorCompleto.Cep;
            TxtFiadorBancoEditar.Text = fiadorCompleto.Banco;
            TxtFiadorChavePixEditar.Text = fiadorCompleto.ChavePix;
            TxtFiadorAgenciaEditar.Text = fiadorCompleto.Agencia;
            TxtFiadorContaEditar.Text = fiadorCompleto.Conta;
            TxtFiadorCodBancoEditar.Text = fiadorCompleto.CodBanco;
            TxtFiadorEmailEditar.Text = fiadorCompleto.Email;
            TxtFiadorTelefoneEditar.Text = fiadorCompleto.Telefone;
            DpFiadorNascimentoEditar.SelectedDate = fiadorCompleto.DataNascimento;

            FiadorModalOverlayEditar.Visibility = Visibility.Visible;
        }

        private void BtnFecharModalFiadorEditar_Click(object sender, RoutedEventArgs e)
        {
            FiadorModalOverlayEditar.Visibility = Visibility.Hidden;
        }

        private async void BtnSalvarFiadorEditar_Click(object sender, RoutedEventArgs e)
        {
            if (FiadoresDataGrid.SelectedItem is not ClienteDAO fiadorSelecionado)
            {
                MessageBox.Show("Selecione um fiador para editar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!_validacaoFiadorEditar.Validar()) return;

            DateTime? dataNascimento = null;
            if (!string.IsNullOrWhiteSpace(DpFiadorNascimentoEditar.Text))
            {
                if (!DateTime.TryParse(DpFiadorNascimentoEditar.Text, out var data))
                {
                    MessageBox.Show("Data de nascimento inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                dataNascimento = data;
            }

            var tipoClienteId = TipoClienteDAO.GetIdPorNome("Fiador", HttpClientFixo);
            if (tipoClienteId == 0)
            {
                MessageBox.Show("Tipo de cliente fiador não encontrado.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var clienteAtualizado = new ClienteDTO
            {
                Id = fiadorSelecionado.Id,
                Nome = TxtFiadorNomeEditar.Text,
                CpfCnpj = TxtFiadorCpfCnpjEditar.Text,
                Identidade = TxtFiadorIdentidadeEditar.Text,
                OrgaoExpedidor = TxtFiadorOrgaoExpedidorEditar.Text,
                Nacionalidade = TxtFiadorNacionalidadeEditar.Text,
                Naturalidade = TxtFiadorNaturalidadeEditar.Text,
                EstadoCivil = TxtFiadorEstadoCivilEditar.Text,
                Profissao = TxtFiadorProfissaoEditar.Text,
                Endereco = TxtFiadorEnderecoEditar.Text,
                NumeroEndereco = TxtFiadorNumeroEnderecoEditar.Text,
                Complemento = TxtFiadorComplementoEditar.Text,
                Bairro = TxtFiadorBairroEditar.Text,
                Cep = TxtFiadorCepEditar.Text,
                Banco = TxtFiadorBancoEditar.Text,
                ChavePix = TxtFiadorChavePixEditar.Text,
                Agencia = TxtFiadorAgenciaEditar.Text,
                Conta = TxtFiadorContaEditar.Text,
                CodBanco = TxtFiadorCodBancoEditar.Text,
                Email = TxtFiadorEmailEditar.Text,
                Telefone = TxtFiadorTelefoneEditar.Text,
                DataNascimento = dataNascimento,
                TipoCliente = new TipoClienteDAO { Id = tipoClienteId },
                Cadastrador = new UsuarioDAO { Id = UsuarioLogado.Id }
            };

            try
            {
                await clienteAtualizado.AtualizarCliente(fiadorSelecionado.Id, HttpClientFixo);
                MessageBox.Show("Fiador atualizado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                FiadorModalOverlayEditar.Visibility = Visibility.Hidden;
                await AdicionarItensGridFiadores();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao atualizar fiador: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnInativarFiador_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show("Tem certeza que deseja inativar?", "Inativar", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            var id = 0;
            if (sender is Button button && button.CommandParameter is int idParam)
            {
                id = idParam;
            }
            else if (FiadoresDataGrid.SelectedItem is ClienteDAO cliente)
            {
                id = cliente.Id;
            }

            if (id == 0)
            {
                MessageBox.Show("Selecione um fiador para inativar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var clienteDto = new ClienteDTO();
                await clienteDto.InativarCliente(id, HttpClientFixo);
                MessageBox.Show("Fiador inativado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                await AdicionarItensGridFiadores();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao inativar fiador: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void BtnFecharModalImovelEditar_Click(object sender, RoutedEventArgs e)
        {
            ImovelModalOverlayEditar.Visibility = Visibility.Hidden;
            ComboProprietariosEditar.Items.Clear();
            ComboIntencaoEditar.Items.Clear();
            ComboTipoImovelEditar.Items.Clear();
            TxtBoxCepEditar.Clear();
            TxtBoxLogradouroEditar.Clear();
            TxtBoxNumeroEditar.Clear();
            TxtBoxPaisEditar.Clear();
            TxtBoxEstadoEditar.Clear();
            TxtBoxCidadeEditar.Clear();
            TxtBoxBairroEditar.Clear();
            TxtBoxComplementoEditar.Clear();
            TxtBoxCondominioEditar.Clear();
            TxtBoxObservacoesEditar.Clear();
            TxtBoxDescricaoEditar.Clear();
            TxtBoxMetragemEditar.Clear();
            TxtBoxValorVendaEditar.Clear();
            TxtBoxValorLocacaoEditar.Clear();
            TxtBoxIptuEditar.Clear();
            TxtBoxTaxaIncendioEditar.Clear();
            TxtBoxForoEditar.Clear();
            TxtBoxQuartosEditar.Clear();
            TxtBoxBanheirosEditar.Clear();
            TxtBoxVagasEditar.Clear();
            TxtBoxAndarEditar.Clear();
            TxtBoxAndaresEditar.Clear();
        }

        private async void BtnExcluir_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show("Tem certeza que deseja excluir?", "Excluir", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (confirm == MessageBoxResult.Yes)
            {
                ImovelDAO imovelSelecionado = ((ImovelDAO)ImoveisDataGrid.SelectedItem);
                ImovelDTO imovel = new ImovelDTO();
                try
                {
                    await imovel.InativarImovel(imovelSelecionado.Id, HttpClientFixo);
                    MessageBox.Show("Imóvel excluído com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                    await AdicionarItensGridImoveis();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Erro ao excluir imóvel: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
        }

        private void BtnAdicionarLocatario_Click(object sender, RoutedEventArgs e)
        {
            LocatarioModalOverlayCriar.Visibility = Visibility.Visible;
        }

        private void BtnFecharModalLocatarioCriar_Click(object sender, RoutedEventArgs e)
        {
            LocatarioModalOverlayCriar.Visibility = Visibility.Hidden;
            TxtLocatarioNomeCriar.Clear();
            TxtLocatarioCpfCnpjCriar.Clear();
            TxtLocatarioIdentidadeCriar.Clear();
            TxtLocatarioOrgaoExpedidorCriar.Clear();
            TxtLocatarioNacionalidadeCriar.Clear();
            TxtLocatarioNaturalidadeCriar.Clear();
            TxtLocatarioEstadoCivilCriar.Clear();
            TxtLocatarioProfissaoCriar.Clear();
            TxtLocatarioEnderecoCriar.Clear();
            TxtLocatarioBancoCriar.Clear();
            TxtLocatarioAgenciaCriar.Clear();
            TxtLocatarioContaCriar.Clear();
            TxtLocatarioCodBancoCriar.Clear();
            TxtLocatarioChavePixCriar.Clear();
            TxtLocatarioEmailCriar.Clear();
            TxtLocatarioTelefoneCriar.Clear();
            DpLocatarioNascimentoCriar.Text = "";
        }

        private async void BtnSalvarLocatarioCriar_Click(object sender, RoutedEventArgs e)
        {
            if (!_validacaoLocatarioCriar.Validar()) return;

            DateTime? dataNascimento = null;
            if (!string.IsNullOrWhiteSpace(DpLocatarioNascimentoCriar.Text))
            {
                if (!DateTime.TryParse(DpLocatarioNascimentoCriar.Text, out var data))
                {
                    MessageBox.Show("Data de nascimento inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                dataNascimento = data;
            }

            int tipoClienteId = TipoClienteDAO.GetIdPorNome("Locatário", HttpClientFixo);
            if (tipoClienteId == 0)
            {
                MessageBox.Show("Tipo de cliente locatário não encontrado.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ClienteDTO cliente = new ClienteDTO
            {
                Nome = TxtLocatarioNomeCriar.Text,
                CpfCnpj = TxtLocatarioCpfCnpjCriar.Text,
                Identidade = TxtLocatarioIdentidadeCriar.Text,
                OrgaoExpedidor = TxtLocatarioOrgaoExpedidorCriar.Text,
                Nacionalidade = TxtLocatarioNacionalidadeCriar.Text,
                Naturalidade = TxtLocatarioNaturalidadeCriar.Text,
                EstadoCivil = TxtLocatarioEstadoCivilCriar.Text,
                Profissao = TxtLocatarioProfissaoCriar.Text,
                Endereco = TxtLocatarioEnderecoCriar.Text,
                NumeroEndereco = TxtLocatarioNumeroEnderecoCriar.Text,
                Complemento = TxtLocatarioComplementoCriar.Text,
                Bairro = TxtLocatarioBairroCriar.Text,
                Cep = TxtLocatarioCepCriar.Text,
                Banco = TxtLocatarioBancoCriar.Text,
                ChavePix = TxtLocatarioChavePixCriar.Text,
                Agencia = TxtLocatarioAgenciaCriar.Text,
                Conta = TxtLocatarioContaCriar.Text,
                CodBanco = TxtLocatarioCodBancoCriar.Text,
                Email = TxtLocatarioEmailCriar.Text,
                Telefone = TxtLocatarioTelefoneCriar.Text,
                DataNascimento = dataNascimento,
                TipoCliente = new TipoClienteDAO { Id = tipoClienteId },
                Cadastrador = new UsuarioDAO { Id = UsuarioLogado.Id }
            };

            try
            {
                await cliente.CadastrarCliente(HttpClientFixo);
                MessageBox.Show("Locatário cadastrado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

                BtnFecharModalLocatarioCriar_Click(sender, e);
                await AdicionarItensGridLocatários();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao cadastrar locatário: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnVisualizarLocatario_Click(object sender, RoutedEventArgs e)
        {
            if (LocatariosDataGrid.SelectedItem is not ClienteDAO locatarioSelecionado)
            {
                MessageBox.Show("Selecione um locatário para visualizar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var listaClientes = await Task.Run(() => ClienteDAO.GetClientes(HttpClientFixo));
            var locatarioCompleto = listaClientes?.Find(cliente => cliente.Id == locatarioSelecionado.Id) ?? locatarioSelecionado;

            TxtLocatarioNomeEditar.Text = locatarioCompleto.Nome;
            TxtLocatarioCpfCnpjEditar.Text = locatarioCompleto.CpfCnpj;
            TxtLocatarioIdAsaasEditar.Text = locatarioCompleto.IdClienteAsaas;
            TxtLocatarioIdentidadeEditar.Text = locatarioCompleto.Identidade;
            TxtLocatarioOrgaoExpedidorEditar.Text = locatarioCompleto.OrgaoExpedidor;
            TxtLocatarioNacionalidadeEditar.Text = locatarioCompleto.Nacionalidade;
            TxtLocatarioNaturalidadeEditar.Text = locatarioCompleto.Naturalidade;
            TxtLocatarioEstadoCivilEditar.Text = locatarioCompleto.EstadoCivil;
            TxtLocatarioProfissaoEditar.Text = locatarioCompleto.Profissao;
            TxtLocatarioEnderecoEditar.Text = locatarioCompleto.Endereco;
            TxtLocatarioNumeroEnderecoEditar.Text = locatarioCompleto.NumeroEndereco;
            TxtLocatarioComplementoEditar.Text = locatarioCompleto.Complemento;
            TxtLocatarioBairroEditar.Text = locatarioCompleto.Bairro;
            TxtLocatarioCepEditar.Text = locatarioCompleto.Cep;
            TxtLocatarioBancoEditar.Text = locatarioCompleto.Banco;
            TxtLocatarioAgenciaEditar.Text = locatarioCompleto.Agencia;
            TxtLocatarioContaEditar.Text = locatarioCompleto.Conta;
            TxtLocatarioCodBancoEditar.Text = locatarioCompleto.CodBanco;
            TxtLocatarioChavePixEditar.Text = locatarioCompleto.ChavePix;
            TxtLocatarioEmailEditar.Text = locatarioCompleto.Email;
            TxtLocatarioTelefoneEditar.Text = locatarioCompleto.Telefone;
            DpLocatarioNascimentoEditar.SelectedDate = locatarioCompleto.DataNascimento;

            LocatarioModalOverlayEditar.Visibility = Visibility.Visible;
        }

        private void BtnFecharModalLocatarioEditar_Click(object sender, RoutedEventArgs e)
        {
            LocatarioModalOverlayEditar.Visibility = Visibility.Hidden;
        }

        private async void BtnSalvarLocatarioEditar_Click(object sender, RoutedEventArgs e)
        {
            if (LocatariosDataGrid.SelectedItem is not ClienteDAO locatarioSelecionado)
            {
                MessageBox.Show("Selecione um locatário para editar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!_validacaoLocatarioEditar.Validar()) return;

            DateTime? dataNascimento = null;
            if (!string.IsNullOrWhiteSpace(DpLocatarioNascimentoEditar.Text))
            {
                if (!DateTime.TryParse(DpLocatarioNascimentoEditar.Text, out var data))
                {
                    MessageBox.Show("Data de nascimento inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                dataNascimento = data;
            }

            var tipoClienteId = TipoClienteDAO.GetIdPorNome("Locatário", HttpClientFixo);
            if (tipoClienteId == 0)
            {
                MessageBox.Show("Tipo de cliente locatário não encontrado.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var clienteAtualizado = new ClienteDTO
            {
                Id = locatarioSelecionado.Id,
                Nome = TxtLocatarioNomeEditar.Text,
                CpfCnpj = TxtLocatarioCpfCnpjEditar.Text,
                Identidade = TxtLocatarioIdentidadeEditar.Text,
                OrgaoExpedidor = TxtLocatarioOrgaoExpedidorEditar.Text,
                Nacionalidade = TxtLocatarioNacionalidadeEditar.Text,
                Naturalidade = TxtLocatarioNaturalidadeEditar.Text,
                EstadoCivil = TxtLocatarioEstadoCivilEditar.Text,
                Profissao = TxtLocatarioProfissaoEditar.Text,
                Endereco = TxtLocatarioEnderecoEditar.Text,
                NumeroEndereco = TxtLocatarioNumeroEnderecoEditar.Text,
                Complemento = TxtLocatarioComplementoEditar.Text,
                Bairro = TxtLocatarioBairroEditar.Text,
                Cep = TxtLocatarioCepEditar.Text,
                Banco = TxtLocatarioBancoEditar.Text,
                ChavePix = TxtLocatarioChavePixEditar.Text,
                Agencia = TxtLocatarioAgenciaEditar.Text,
                Conta = TxtLocatarioContaEditar.Text,
                CodBanco = TxtLocatarioCodBancoEditar.Text,
                Email = TxtLocatarioEmailEditar.Text,
                Telefone = TxtLocatarioTelefoneEditar.Text,
                DataNascimento = dataNascimento,
                TipoCliente = new TipoClienteDAO { Id = tipoClienteId },
                Cadastrador = new UsuarioDAO { Id = UsuarioLogado.Id }
            };

            try
            {
                await clienteAtualizado.AtualizarCliente(locatarioSelecionado.Id, HttpClientFixo);
                MessageBox.Show("Locatário atualizado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                LocatarioModalOverlayEditar.Visibility = Visibility.Hidden;
                await AdicionarItensGridLocatários();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao atualizar locatário: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnInativarLocatario_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show("Tem certeza que deseja inativar?", "Inativar", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            var id = 0;
            if (sender is Button button && button.CommandParameter is int idParam)
            {
                id = idParam;
            }
            else if (LocatariosDataGrid.SelectedItem is ClienteDAO cliente)
            {
                id = cliente.Id;
            }

            if (id == 0)
            {
                MessageBox.Show("Selecione um locatário para inativar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var clienteDto = new ClienteDTO();
                await clienteDto.InativarCliente(id, HttpClientFixo);
                MessageBox.Show("Locatário inativado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                await AdicionarItensGridLocatários();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao inativar locatário: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SearchBarProprietarios_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                var texto = SearchBarProprietarios.Text?.ToLower() ?? string.Empty;
                var itens = ProprietariosDataGrid.ItemsSource;

                foreach (var it in itens)
                {
                    var cliente = it as ClienteDAO;
                    if (cliente != null)
                    {
                        var corresponde = string.IsNullOrWhiteSpace(texto) ||
                                         (cliente.Nome?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.CpfCnpj?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.Email?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.Telefone?.ToLower().Contains(texto) ?? false) ||
                                         (cliente.Endereco?.ToLower().Contains(texto) ?? false);
                        var row = ProprietariosDataGrid.ItemContainerGenerator.ContainerFromItem(it) as DataGridRow;
                        if (row != null)
                        {
                            row.Visibility = corresponde ? Visibility.Visible : Visibility.Collapsed;
                        }
                    }
                }
            }
        }

        private async void BtnInativarProprietario_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show("Tem certeza que deseja inativar?", "Inativar", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            var id = 0;
            if (sender is Button button && button.CommandParameter is int idParam)
            {
                id = idParam;
            }
            else if (sender is Button btn && btn.CommandParameter is string idText && int.TryParse(idText, out var parsedId))
            {
                id = parsedId;
            }
            else if (ProprietariosDataGrid.SelectedItem is ClienteDAO cliente)
            {
                id = cliente.Id;
            }

            if (id == 0)
            {
                MessageBox.Show("Selecione um proprietário para inativar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var clienteDto = new ClienteDTO();
                await clienteDto.InativarCliente(id, HttpClientFixo);
                MessageBox.Show("Proprietário inativado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                await AdicionarItensGridProprietarios();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao inativar proprietário: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

		private void BtnAdicionarFotos_Click(object sender, RoutedEventArgs e)
		{
			Microsoft.Win32.OpenFileDialog openFileDlg = new Microsoft.Win32.OpenFileDialog();
			openFileDlg.Multiselect = true;
			Nullable<bool> result = openFileDlg.ShowDialog();

			if (result == true)
			{
				foreach (string fileName in openFileDlg.FileNames)
				{
					if (fileName == null) continue;
					if (!File.Exists(fileName)) continue;
					if (!fileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) &&
						!fileName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) &&
						!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
						!fileName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) &&
						!fileName.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase))
					{
						MessageBox.Show($"Arquivo '{fileName}' não é um formato de imagem suportado.", "Formato Não Suportado", MessageBoxButton.OK, MessageBoxImage.Warning);
						continue;
					}
					string filePath = fileName;
					byte[] binFotoOriginal = File.ReadAllBytes(filePath);
					byte[] binFoto;
					try
					{
						binFoto = RedimensionarImagem(binFotoOriginal, LarguraPadraoFoto, AlturaPadraoFoto, TamanhoMaximoFotoBytes);
					}
					catch (Exception ex)
					{
						MessageBox.Show($"Erro ao processar imagem '{fileName}': {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
						continue;
					}
					_fotosSelecionadasBinario.Add(binFoto);
					_fotoIdsPreview.Add(null);
					var bitmap = new BitmapImage();
					using (var stream = new MemoryStream(binFoto))
					{
						bitmap.BeginInit();
						bitmap.CacheOption = BitmapCacheOption.OnLoad;
						bitmap.StreamSource = stream;
						bitmap.EndInit();
						bitmap.Freeze();
					}
					_fotosSelecionadasPreview.Add(bitmap);
				}
			}
		}

		/// <summary>
		/// Redimensiona e recomprime uma imagem para respeitar um tamanho máximo em pixels (sem ultrapassar,
		/// sem ampliar imagens menores) e um tamanho máximo em bytes, reduzindo a qualidade JPEG progressivamente
		/// se necessário. Retorna sempre a imagem codificada em JPEG.
		/// </summary>
		private static byte[] RedimensionarImagem(byte[] imagemOriginal, int larguraMaxima, int alturaMaxima, long tamanhoMaximoBytes)
		{
			if (imagemOriginal == null || imagemOriginal.Length == 0)
			{
				throw new ArgumentException("Imagem inválida.", nameof(imagemOriginal));
			}

			BitmapFrame frame;
			using (var streamOriginal = new MemoryStream(imagemOriginal))
			{
				var decoder = BitmapDecoder.Create(streamOriginal, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
				frame = decoder.Frames[0];

				var larguraOriginal = frame.PixelWidth;
				var alturaOriginal = frame.PixelHeight;

				var escala = Math.Min(1.0, Math.Min((double)larguraMaxima / larguraOriginal, (double)alturaMaxima / alturaOriginal));

				if (escala < 1.0)
				{
					var transformado = new TransformedBitmap(frame, new ScaleTransform(escala, escala));
					var novoFrame = BitmapFrame.Create(transformado);
					novoFrame.Freeze();
					frame = novoFrame;
				}
				else
				{
					frame.Freeze();
				}
			}

			byte[] resultado = CodificarJpeg(frame, 90);

			var qualidade = 80;
			while (resultado.Length > tamanhoMaximoBytes && qualidade >= 30)
			{
				resultado = CodificarJpeg(frame, qualidade);
				qualidade -= 10;
			}

			return resultado;
		}

		private static byte[] CodificarJpeg(BitmapFrame frame, int qualidade)
		{
			var encoder = new JpegBitmapEncoder { QualityLevel = qualidade };
			encoder.Frames.Add(frame);

			using var streamSaida = new MemoryStream();
			encoder.Save(streamSaida);
			return streamSaida.ToArray();
		}

        private void UploadDropArea_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        private void UploadDropArea_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }

        private void UploadDropArea_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                foreach (var filePath in files)
                {
                    try
                    {
                        var ext = System.IO.Path.GetExtension(filePath)?.ToLowerInvariant();
                        if (ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".webp" || ext == ".bmp")
                        {
                            byte[] binFotoOriginal = File.ReadAllBytes(filePath);
                            byte[] binFoto = RedimensionarImagem(binFotoOriginal, LarguraPadraoFoto, AlturaPadraoFoto, TamanhoMaximoFotoBytes);
                            _fotosSelecionadasBinario.Add(binFoto);
							_fotoIdsPreview.Add(null);
                            var bitmap = new BitmapImage();
                            using (var stream = new MemoryStream(binFoto))
                            {
                                bitmap.BeginInit();
                                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                                bitmap.StreamSource = stream;
                                bitmap.EndInit();
                                bitmap.Freeze();
                            }
                            _fotosSelecionadasPreview.Add(bitmap);
                        }
                    } 
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Erro ao carregar imagem: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private void BtnRemoverFoto_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.CommandParameter is ImageSource img)
            {
				int index = _fotosSelecionadasPreview.IndexOf(img);
				if (index >= 0)
				{
					_fotosSelecionadasPreview.RemoveAt(index);
					if (index < _fotosSelecionadasBinario.Count)
					{
						_fotosSelecionadasBinario.RemoveAt(index);
					}
					if (index < _fotoIdsPreview.Count)
					{
						var fotoId = _fotoIdsPreview[index];
						_fotoIdsPreview.RemoveAt(index);
						if (fotoId.HasValue)
						{
							_fotosRemovidas.Add(fotoId.Value);
						}
					}
				}
			}
		}

		private async void BtnBaixarFoto_Click(object sender, RoutedEventArgs e)
		{
			if (sender is not Button btn || btn.CommandParameter is not ImageSource img)
			{
				return;
			}

			int index = _fotosSelecionadasPreview.IndexOf(img);
			if (index < 0)
			{
				return;
			}

			btn.IsEnabled = false;
			try
			{
				byte[] binFoto = null;
				var fotoId = index < _fotoIdsPreview.Count ? _fotoIdsPreview[index] : null;

				if (fotoId.HasValue)
				{
					var foto = await FotoDAO.GetFotoPorId(fotoId.Value, HttpClientFixo);
					binFoto = foto?.Bin;
				}
				else if (index < _fotosSelecionadasBinario.Count)
				{
					binFoto = _fotosSelecionadasBinario[index];
				}

				if (binFoto == null || binFoto.Length == 0)
				{
					MessageBox.Show("Não foi possível obter a foto para download.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
					return;
				}

				var pastaDownloads = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
				Directory.CreateDirectory(pastaDownloads);

				var nomeArquivo = $"Foto_Imovel_{_idImovelCadastrado}_{DateTime.Now:yyyyMMddHHmmssfff}.jpg";
				var caminhoCompleto = System.IO.Path.Combine(pastaDownloads, nomeArquivo);

				File.WriteAllBytes(caminhoCompleto, binFoto);
			}
			catch (Exception ex)
			{
				MessageBox.Show($"Erro ao baixar foto: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
			}
			finally
			{
				btn.IsEnabled = true;
			}
		}

		private void BtnFecharModalImovelFotoCriar_Click(object sender, RoutedEventArgs e)
        {
			ImovelFotosModalOverlayCriar.Visibility = Visibility.Hidden;
			ImovelFotosModalOverlayEditar.Visibility = Visibility.Hidden;
            _fotosSelecionadasPreview.Clear();
            _fotosSelecionadasBinario.Clear();
			_fotoIdsPreview.Clear();
			_fotosRemovidas.Clear();
            _idImovelCadastrado = 0;
        }

        private async void BtnCadastrarModalImovelFotoCriar_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                for (int i = 0; i < _fotosSelecionadasBinario.Count; i++)
                {
                    FotoDTO foto = new FotoDTO
                    {
                        ImovelId = _idImovelCadastrado,
                        Bin = _fotosSelecionadasBinario[i],
                        NomeArquivo = $"ImovelId[{_idImovelCadastrado}] - Foto[{i}]",
                        CadastradorId = UsuarioLogado.Id,
                        TipoFoto = 1,
                        Principal = false
                    };

                    await foto.CadastrarFoto(HttpClientFixo);
                }

                MessageBox.Show("Fotos cadastradas com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                ImovelFotosModalOverlayCriar.Visibility = Visibility.Hidden;
                _fotosSelecionadasPreview.Clear();
                _fotosSelecionadasBinario.Clear();
				_fotoIdsPreview.Clear();
				_fotosRemovidas.Clear();
                _idImovelCadastrado = 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao cadastrar fotos: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }

		private async void BtnEditarFotos_Click(object sender, RoutedEventArgs e)
		{
			if (ImoveisDataGrid.SelectedItem is not ImovelDAO imovelSelecionado)
			{
				MessageBox.Show("Selecione um imóvel para editar as fotos.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
				return;
			}

			ImovelModalOverlayEditar.Visibility = Visibility.Hidden;
			_idImovelCadastrado = imovelSelecionado.Id;
			ImovelFotosModalOverlayEditar.Visibility = Visibility.Visible;

			_fotosSelecionadasPreview.Clear();
			_fotosSelecionadasBinario.Clear();
			_fotoIdsPreview.Clear();
			_fotosRemovidas.Clear();

			try
			{
                var fotosImovel = await FotoDAO.GetFotosPorImovel(_idImovelCadastrado, HttpClientFixo);

				foreach (var foto in fotosImovel)
				{
					if (foto.Bin == null || foto.Bin.Length == 0) continue;

					_fotosSelecionadasBinario.Add(foto.Bin);
					_fotoIdsPreview.Add(foto.Id);
					var bitmap = new BitmapImage();
					using (var stream = new MemoryStream(foto.Bin))
					{
						bitmap.BeginInit();
						bitmap.CacheOption = BitmapCacheOption.OnLoad;
						bitmap.StreamSource = stream;
						bitmap.EndInit();
						bitmap.Freeze();
					}
					_fotosSelecionadasPreview.Add(bitmap);
				}
			}
			catch (Exception ex)
			{
				MessageBox.Show($"Erro ao carregar fotos do imóvel: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
			}

		}
		private void BtnFecharModalImovelFotoEditar_Click(object sender, RoutedEventArgs e)
		{
			_fotosSelecionadasBinario.Clear();
			_fotosSelecionadasPreview.Clear();
			_fotoIdsPreview.Clear();
			_fotosRemovidas.Clear();

			ImovelFotosModalOverlayEditar.Visibility = Visibility.Hidden;

			ImovelModalOverlayEditar.Visibility = Visibility.Visible;
		}

		private async void BtnCriarModalImovelFotoEditar_Click(object sender, RoutedEventArgs e)
		{
			try
			{
				foreach (var fotoId in _fotosRemovidas)
				{
					var fotoDto = new FotoDTO();
					await fotoDto.InativarFoto(fotoId, HttpClientFixo);
				}

				for (int i = 0; i < _fotosSelecionadasBinario.Count; i++)
				{
					if (_fotoIdsPreview.Count > i && _fotoIdsPreview[i].HasValue)
					{
						continue;
					}

					FotoDTO foto = new FotoDTO
					{
						ImovelId = _idImovelCadastrado,
						Bin = _fotosSelecionadasBinario[i],
						NomeArquivo = $"ImovelId[{_idImovelCadastrado}] - Foto[{i}]",
						CadastradorId = UsuarioLogado.Id,
						TipoFoto = 1,
						Principal = false
					};

                    await foto.CadastrarFoto(HttpClientFixo);
				}

				MessageBox.Show("Fotos atualizadas com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
				ImovelFotosModalOverlayEditar.Visibility = Visibility.Hidden;
				_fotosSelecionadasBinario.Clear();
				_fotosSelecionadasPreview.Clear();
				_fotoIdsPreview.Clear();
				_fotosRemovidas.Clear();
				_idImovelCadastrado = 0;
				ImovelModalOverlayEditar.Visibility = Visibility.Visible;
			}
			catch (Exception ex)
			{
				MessageBox.Show($"Erro ao atualizar fotos: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
			}
		}

        private void SearchBarImoveis_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                var texto = SearchBarImoveis.Text.ToLower();
                var itens = ImoveisDataGrid.ItemsSource;

                foreach (var it in itens)
                {
                    var imovel = it as ImovelDAO;
                    if (imovel != null)
                    {
                        var corresponde = imovel.NomeProprietario.ToLower().Contains(texto) ||
                                         imovel.Logradouro.ToLower().Contains(texto) ||
                                         imovel.Cidade.ToLower().Contains(texto) ||
                                         imovel.Bairro.ToLower().Contains(texto) ||
                                         imovel.Cep.ToLower().Contains(texto) ||
                                         imovel.Intencao.Nome.ToLower().Contains(texto) ||
                                         imovel.ValorVenda.ToString().ToLower().Contains(texto) ||
                                         imovel.ValorLocacao.ToString().ToLower().Contains(texto) ||
                                         imovel.Metragem.ToString().ToLower().Contains(texto);
                        var row = ImoveisDataGrid.ItemContainerGenerator.ContainerFromItem(it) as DataGridRow;
                        if (row != null)
                        {
                            row.Visibility = corresponde ? Visibility.Visible : Visibility.Collapsed;
                        }
                    }
                }
            }
        }

        private void BtnAdicionarProprietario_Click(object sender, RoutedEventArgs e)
        {
            ProprietarioModalOverlayCriar.Visibility = Visibility.Visible;
        }

        private void BtnFecharModalProprietarioCriar_Click(object sender, RoutedEventArgs e)
        {
            ProprietarioModalOverlayCriar.Visibility = Visibility.Hidden;
            TxtProprietarioNomeCriar.Clear();
            TxtProprietarioCpfCnpjCriar.Clear();
            TxtProprietarioIdAsaasCriar.Clear();
            TxtProprietarioIdentidadeCriar.Clear();
            TxtProprietarioOrgaoExpedidorCriar.Clear();
            TxtProprietarioNacionalidadeCriar.Clear();
            TxtProprietarioNaturalidadeCriar.Clear();
            TxtProprietarioEstadoCivilCriar.Clear();
            TxtProprietarioProfissaoCriar.Clear();
            TxtProprietarioEnderecoCriar.Clear();
            TxtProprietarioNumeroEnderecoCriar.Clear();
            TxtProprietarioComplementoCriar.Clear();
            TxtProprietarioBairroCriar.Clear();
            TxtProprietarioCepCriar.Clear();
            TxtProprietarioChavePixCriar.Clear();
            TxtProprietarioBancoCriar.Clear();
            TxtProprietarioAgenciaCriar.Clear();
            TxtProprietarioContaCriar.Clear();
            TxtProprietarioCodBancoCriar.Clear();
            TxtProprietarioEmailCriar.Clear();
            TxtProprietarioTelefoneCriar.Clear();
            DpProprietarioNascimentoCriar.Text = "";
        }

        private async void BtnSalvarProprietarioCriar_Click(object sender, RoutedEventArgs e)
        {
            if (!_validacaoProprietarioCriar.Validar()) return;

            DateTime? dataNascimento = null;
            if (!string.IsNullOrWhiteSpace(DpProprietarioNascimentoCriar.Text))
            {
                if (!DateTime.TryParse(DpProprietarioNascimentoCriar.Text, out var data))
                {
                    MessageBox.Show("Data de nascimento inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                dataNascimento = data;
            }

            int tipoClienteId = TipoClienteDAO.GetIdPorNome("Proprietário", HttpClientFixo);
            if (tipoClienteId == 0)
            {
                MessageBox.Show("Tipo de cliente proprietário não encontrado.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ClienteDTO cliente = new ClienteDTO
            {
                Nome = TxtProprietarioNomeCriar.Text,
                CpfCnpj = TxtProprietarioCpfCnpjCriar.Text,
                Identidade = TxtProprietarioIdentidadeCriar.Text,
                OrgaoExpedidor = TxtProprietarioOrgaoExpedidorCriar.Text,
                Nacionalidade = TxtProprietarioNacionalidadeCriar.Text,
                Naturalidade = TxtProprietarioNaturalidadeCriar.Text,
                EstadoCivil = TxtProprietarioEstadoCivilCriar.Text,
                Profissao = TxtProprietarioProfissaoCriar.Text,
                Endereco = TxtProprietarioEnderecoCriar.Text,
                NumeroEndereco = TxtProprietarioNumeroEnderecoCriar.Text,
                Complemento = TxtProprietarioComplementoCriar.Text,
                Bairro = TxtProprietarioBairroCriar.Text,
                Cep = TxtProprietarioCepCriar.Text,
                Agencia = TxtProprietarioAgenciaCriar.Text,
                Conta = TxtProprietarioContaCriar.Text,
                ChavePix = TxtProprietarioChavePixCriar.Text,
                CodBanco = TxtProprietarioCodBancoCriar.Text,
                Banco = TxtProprietarioBancoCriar.Text,
                Email = TxtProprietarioEmailCriar.Text,
                Telefone = TxtProprietarioTelefoneCriar.Text,
                DataNascimento = dataNascimento,
                TipoCliente = new TipoClienteDAO { Id = tipoClienteId },
                Cadastrador = new UsuarioDAO { Id = UsuarioLogado.Id }
            };

            try
            {
                await cliente.CadastrarCliente(HttpClientFixo);
                MessageBox.Show("Proprietário cadastrado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

                ProprietarioModalOverlayCriar.Visibility = Visibility.Hidden;
                TxtProprietarioNomeCriar.Clear();
                TxtProprietarioCpfCnpjCriar.Clear();
                TxtProprietarioIdentidadeCriar.Clear();
                TxtProprietarioOrgaoExpedidorCriar.Clear();
                TxtProprietarioNacionalidadeCriar.Clear();
                TxtProprietarioNaturalidadeCriar.Clear();
                TxtProprietarioEstadoCivilCriar.Clear();
                TxtProprietarioProfissaoCriar.Clear();
                TxtProprietarioEnderecoCriar.Clear();
                TxtProprietarioBancoCriar.Clear();
                TxtProprietarioAgenciaCriar.Clear();
                TxtProprietarioContaCriar.Clear();
                TxtProprietarioCodBancoCriar.Clear();
                TxtProprietarioEmailCriar.Clear();
                TxtProprietarioTelefoneCriar.Clear();
                DpProprietarioNascimentoCriar.Text = "";

                await AdicionarItensGridProprietarios();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao cadastrar proprietário: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnVisualizarProprietario_Click(object sender, RoutedEventArgs e)
        {
            if (ProprietariosDataGrid.SelectedItem is not ClienteDAO proprietarioSelecionado)
            {
                MessageBox.Show("Selecione um proprietário para visualizar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            TxtProprietarioNomeEditar.Text = proprietarioSelecionado.Nome;
            TxtProprietarioCpfCnpjEditar.Text = proprietarioSelecionado.CpfCnpj;
            TxtProprietarioIdAsaasEditar.Text = proprietarioSelecionado.IdClienteAsaas;
            TxtProprietarioIdentidadeEditar.Text = proprietarioSelecionado.Identidade;
            TxtProprietarioOrgaoExpedidorEditar.Text = proprietarioSelecionado.OrgaoExpedidor;
            TxtProprietarioNacionalidadeEditar.Text = proprietarioSelecionado.Nacionalidade;
            TxtProprietarioNaturalidadeEditar.Text = proprietarioSelecionado.Naturalidade;
            TxtProprietarioEstadoCivilEditar.Text = proprietarioSelecionado.EstadoCivil;
            TxtProprietarioProfissaoEditar.Text = proprietarioSelecionado.Profissao;
            TxtProprietarioEnderecoEditar.Text = proprietarioSelecionado.Endereco;
            TxtProprietarioNumeroEnderecoEditar.Text = proprietarioSelecionado.NumeroEndereco;
            TxtProprietarioComplementoEditar.Text = proprietarioSelecionado.Complemento;
            TxtProprietarioBairroEditar.Text = proprietarioSelecionado.Bairro;
            TxtProprietarioCepEditar.Text = proprietarioSelecionado.Cep;
            TxtProprietarioChavePixEditar.Text = proprietarioSelecionado.ChavePix;
            TxtProprietarioBancoEditar.Text = proprietarioSelecionado.Banco;
            TxtProprietarioAgenciaEditar.Text = proprietarioSelecionado.Agencia;
            TxtProprietarioContaEditar.Text = proprietarioSelecionado.Conta;
            TxtProprietarioCodBancoEditar.Text = proprietarioSelecionado.CodBanco;
            TxtProprietarioEmailEditar.Text = proprietarioSelecionado.Email;    
            TxtProprietarioTelefoneEditar.Text = proprietarioSelecionado.Telefone;
            DpProprietarioNascimentoEditar.SelectedDate = proprietarioSelecionado.DataNascimento;        

            ProprietarioModalOverlayEditar.Visibility = Visibility.Visible;
        }

        private void BtnFecharModalProprietarioEditar_Click(object sender, RoutedEventArgs e)
        {
            ProprietarioModalOverlayEditar.Visibility = Visibility.Hidden;
        }

        private async void BtnSalvarProprietarioEditar_Click(object sender, RoutedEventArgs e)
        {
            if (ProprietariosDataGrid.SelectedItem is not ClienteDAO proprietarioSelecionado)
            {
                MessageBox.Show("Selecione um proprietário para editar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!_validacaoProprietarioEditar.Validar()) return;

            DateTime? dataNascimento = null;
            if (!string.IsNullOrWhiteSpace(DpProprietarioNascimentoEditar.Text))
            {
                if (!DateTime.TryParse(DpProprietarioNascimentoEditar.Text, out var data))
                {
                    MessageBox.Show("Data de nascimento inválida.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                dataNascimento = data;
            }

            var tipoClienteId = TipoClienteDAO.GetIdPorNome("Proprietário", HttpClientFixo);
            if (tipoClienteId == 0)
            {
                MessageBox.Show("Tipo de cliente proprietário não encontrado.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var clienteAtualizado = new ClienteDTO
            {
                Nome = TxtProprietarioNomeEditar.Text,
                CpfCnpj = TxtProprietarioCpfCnpjEditar.Text,
                Identidade = TxtProprietarioIdentidadeEditar.Text,
                OrgaoExpedidor = TxtProprietarioOrgaoExpedidorEditar.Text,
                Nacionalidade = TxtProprietarioNacionalidadeEditar.Text,
                Naturalidade = TxtProprietarioNaturalidadeEditar.Text,
                EstadoCivil = TxtProprietarioEstadoCivilEditar.Text,
                Profissao = TxtProprietarioProfissaoEditar.Text,
                Endereco = TxtProprietarioEnderecoEditar.Text,
                NumeroEndereco = TxtProprietarioNumeroEnderecoEditar.Text,
                Complemento = TxtProprietarioComplementoEditar.Text,
                Bairro = TxtProprietarioBairroEditar.Text,
                Cep = TxtProprietarioCepEditar.Text,
                Banco = TxtProprietarioBancoEditar.Text,
                ChavePix = TxtProprietarioChavePixEditar.Text,
                Agencia = TxtProprietarioAgenciaEditar.Text,
                Conta = TxtProprietarioContaEditar.Text,
                CodBanco = TxtProprietarioCodBancoEditar.Text,
                Email = TxtProprietarioEmailEditar.Text,
                Telefone = TxtProprietarioTelefoneEditar.Text,
                DataNascimento = dataNascimento,
                TipoCliente = new TipoClienteDAO { Id = tipoClienteId },
                Cadastrador = new UsuarioDAO { Id = UsuarioLogado.Id }
            };

            try
            {
                await clienteAtualizado.AtualizarCliente(proprietarioSelecionado.Id, HttpClientFixo);
                MessageBox.Show("Proprietário atualizado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

                ProprietarioModalOverlayEditar.Visibility = Visibility.Hidden;
                await AdicionarItensGridProprietarios();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao atualizar proprietário: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static bool ValidarTestemunhas(out string[] testemunhas, params TextBox[] campos)
        {
            testemunhas = campos.Select(campo => string.IsNullOrWhiteSpace(campo.Text) ? null : campo.Text.Trim()).ToArray();
            var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < testemunhas.Length; i++)
            {
                var email = testemunhas[i];
                if (email == null) continue;
                if (email.Length > 255 || email.Any(char.IsWhiteSpace) ||
                    !System.Net.Mail.MailAddress.TryCreate(email, out var endereco) ||
                    !string.Equals(endereco.Address, email, StringComparison.OrdinalIgnoreCase) ||
                    !string.IsNullOrEmpty(endereco.DisplayName))
                {
                    MessageBox.Show($"Informe um e-mail válido de até 255 caracteres para a testemunha {i + 1}.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    campos[i].Focus();
                    return false;
                }
                if (!emails.Add(email))
                {
                    MessageBox.Show("Os e-mails das testemunhas devem ser distintos.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    campos[i].Focus();
                    return false;
                }
            }
            return true;
        }

        private async void BtnSalvarContratoCriar_Click(object sender, RoutedEventArgs e)
        {
            string nomeContrato = TxtContratoNomeCriar.Text;
            TipoContratoDAO tipoContratoSelecionado = ComboTipoContratoCriar.SelectedItem as TipoContratoDAO;
            ModalidadeContratoDAO modalidadeSelecionada = ComboModalidadeContratoCriar.SelectedItem as ModalidadeContratoDAO;
            ObjetoContratoDAO objetoSelecionado = ComboObjetoContratoCriar.SelectedItem as ObjetoContratoDAO;
            ClienteDAO proprietarioSelecionado = ComboContratoProprietarioCriar.SelectedItem as ClienteDAO;
            ImovelDAO imovelSelecionado = ComboContratoImovelCriar.SelectedItem as ImovelDAO;
            ClienteDAO locatario1Selecionado = ComboContratoContratante1Criar.SelectedItem as ClienteDAO;
            ClienteDAO locatario2Selecionado = ComboContratoContratante2Criar.SelectedItem as ClienteDAO;
            ClienteDAO locatario3Selecionado = ComboContratoContratante3Criar.SelectedItem as ClienteDAO;
            ClienteDAO locatario4Selecionado = ComboContratoContratante4Criar.SelectedItem as ClienteDAO;
            ClienteDAO fiadorSelecionado = ComboContratoFiadorCriar.SelectedItem as ClienteDAO;
            ClienteDAO fiador2Selecionado = ComboContratoFiador2Criar.SelectedItem as ClienteDAO;
            DateTime? inicio = DpContratoDataInicioCriar.SelectedDate;
            string proposta = TxtContratoPropostaSegFiancaCriar.Text;
            string apolice = TxtContratoApoliceSegFiancaCriar.Text;
            var valorContratoTexto = TxtContratoValorCriar.Text;
            bool contratoPreenchido = _validacaoContratoCriar.Validar();
            bool testemunhasPreenchidas = _validacaoTestemunhasCriar.Validar();
            if (!contratoPreenchido || !testemunhasPreenchidas)
            {
                if (testemunhasPreenchidas) MessageBox.Show("Por favor, preencha todos os campos obrigatórios. (*)", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (!PodeSalvarRepasse(_repasseContratoCriar)) return;
            if (!ValidarTestemunhas(out var testemunhas, TxtContratoTestemunha1Criar, TxtContratoTestemunha2Criar, TxtContratoTestemunha3Criar)) return;

            if (!int.TryParse(TxtContratoPrazoMesesCriar.Text, out int prazo))
            {
                MessageBox.Show("Prazo inválido Utilize apenas números.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!decimal.TryParse(valorContratoTexto, NumberStyles.Number, CultureInfo.CurrentCulture, out var valorContrato))
            {
                MessageBox.Show("Valor do contrato inválido. Utilize apenas números.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!int.TryParse(DpContratoVencimentoCriar.Text, out int vencimento) || (vencimento < 1 || vencimento > 31))
            {
                MessageBox.Show("Vencimento inválido Utilize apenas números de 1 a 31.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (PossuiContratantesRepetidos(locatario1Selecionado, locatario2Selecionado, locatario3Selecionado, locatario4Selecionado))
            {
                MessageBox.Show("Não é permitido repetir contratantes.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (string.IsNullOrWhiteSpace(nomeContrato) ||
                tipoContratoSelecionado == null ||
                modalidadeSelecionada == null ||
                objetoSelecionado == null ||
                proprietarioSelecionado == null ||
                imovelSelecionado == null ||
                locatario1Selecionado == null ||
                inicio == null)
            {
                MessageBox.Show("Por favor, preencha todos os campos obrigatórios.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!ConfirmarProprietarioRepasse(_repasseContratoCriar, proprietarioSelecionado.Id)) return;
            ContratoDTO contrato = new ContratoDTO
            {
                Nome = nomeContrato,
                Cadastrador = new UsuarioDAO { Id = UsuarioLogado.Id },
                TipoContrato = tipoContratoSelecionado,
                ModalidadeContrato = modalidadeSelecionada,
                ObjetoContrato = objetoSelecionado,
                Proprietario = proprietarioSelecionado,
                Imovel = imovelSelecionado,
                Contratante1 = locatario1Selecionado,
                Contratante2 = locatario2Selecionado,
                Contratante3 = locatario3Selecionado,
                Contratante4 = locatario4Selecionado,
                Fiador = fiadorSelecionado,
                Fiador2 = fiador2Selecionado,
                ValorContrato = valorContrato,
                RepasseAutomatico = _administradorRepasse && _repasseContratoCriar.Automatico,
                ContaRepasse1 = _administradorRepasse ? _repasseContratoCriar.Conta1 : null,
                ContaRepasse2 = _administradorRepasse ? _repasseContratoCriar.Conta2 : null,
                DataInicioVigencia = inicio.Value,
                PrazoMeses = prazo,
                Vencimento = vencimento,
                PropostaSegFianca = proposta,
                ApoliceSegFianca = apolice,
                Testemunha1 = testemunhas[0],
                Testemunha2 = testemunhas[1],
                Testemunha3 = testemunhas[2]

            };

            BtnSalvarContratoCriar.IsEnabled = false;
            BtnFecharModalContratosCriar.IsEnabled = false;
            try
            {
                await contrato.CadastrarContrato(HttpClientFixo);
            }
            catch (Imob.Services.CriacaoPendenteException ex)
            {
                InformarCriacaoPendente(ex);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao cadastrar contrato: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            finally
            {
                BtnSalvarContratoCriar.IsEnabled = true;
                BtnFecharModalContratosCriar.IsEnabled = true;
            }

            MessageBox.Show("Contrato cadastrado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

            TxtContratoNomeCriar.Clear();
            ComboModalidadeContratoCriar.SelectedItem = null;
            ComboObjetoContratoCriar.SelectedItem = null;
            ComboContratoProprietarioCriar.SelectedItem = null;
            ComboContratoImovelCriar.SelectedItem = null;
            ComboContratoContratante1Criar.SelectedItem = null;
            ComboContratoContratante2Criar.SelectedItem = null;
            ComboContratoContratante3Criar.SelectedItem = null;
            ComboContratoContratante4Criar.SelectedItem = null;
            ComboContratoFiadorCriar.SelectedItem = null;
            ComboContratoFiador2Criar.SelectedItem = null;
            DpContratoDataInicioCriar.SelectedDate = null;
            TxtContratoPrazoMesesCriar.Clear();
            TxtContratoValorCriar.Clear();
            DpContratoVencimentoCriar.Clear();
            TxtContratoPropostaSegFiancaCriar.Clear();
            TxtContratoApoliceSegFiancaCriar.Clear();
            TxtContratoTestemunha1Criar.Clear();
            TxtContratoTestemunha2Criar.Clear();
            TxtContratoTestemunha3Criar.Clear();
            _repasseContratoCriar = new ConfiguracaoRepasseTela();

            AtualizarPermissoesModalidadeCriar();
            AtualizarFiltroProprietarioImovelCriar(true);
            AtualizarFiltroContratantesCriar();

            ContratoModalOverlayCriar.Visibility = Visibility.Hidden;

            await AdicionarItensGridContratos();
        }

        private async void BtnSalvarContratoVisualizar_Click(object sender, RoutedEventArgs e)
        {
            if (ContratosDataGrid.SelectedItem is not ContratoDAO contratoSelecionado)
            {
                MessageBox.Show("Nenhum contrato selecionado.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            static int? ObterIdSelecionado(ComboBox comboBox)
            {
                if (comboBox.SelectedItem == null)
                {
                    return null;
                }

                return comboBox.SelectedValue switch
                {
                    int idInt => idInt,
                    long idLong => (int)idLong,
                    string idTexto when int.TryParse(idTexto, out var idParseado) => idParseado,
                    _ => null
                };
            }

            string nomeContrato = TxtContratoNomeVisualizar.Text;
            int? tipoContratoId = ObterIdSelecionado(ComboTipoContratoVisualizar);
            int? modalidadeId = ObterIdSelecionado(ComboModalidadeContratoVisualizar);
            var modalidadeSelecionada = ComboModalidadeContratoVisualizar.SelectedItem as ModalidadeContratoDAO;
            int? objetoId = ObterIdSelecionado(ComboObjetoContratoVisualizar);
            int? proprietarioId = ObterIdSelecionado(ComboContratoProprietarioVisualizar);
            int? imovelId = ObterIdSelecionado(ComboContratoImovelVisualizar);
            int? locatario1Id = ObterIdSelecionado(ComboContratoContratante1Visualizar);
            int? locatario2Id = ObterIdSelecionado(ComboContratoContratante2Visualizar);
            int? locatario3Id = ObterIdSelecionado(ComboContratoContratante3Visualizar);
            int? locatario4Id = ObterIdSelecionado(ComboContratoContratante4Visualizar);
            int? fiadorId = ObterIdSelecionado(ComboContratoFiadorVisualizar);
            int? fiador2Id = ObterComboContratoFiador2Visualizar() is ComboBox comboContratoFiador2Visualizar
                ? ObterIdSelecionado(comboContratoFiador2Visualizar)
                : null;
            DateTime? inicio = DpContratoDataInicioVisualizar.SelectedDate;
            string proposta = TxtContratoPropostaSegFiancaVisualizar.Text;
            string apolice = TxtContratoApoliceSegFiancaVisualizar.Text;
            var valorContratoTexto = TxtContratoValorVisualizar.Text;
            bool contratoPreenchido = _validacaoContratoEditar.Validar();
            bool testemunhasPreenchidas = _validacaoTestemunhasEditar.Validar();
            if (!contratoPreenchido || !testemunhasPreenchidas)
            {
                if (testemunhasPreenchidas) MessageBox.Show("Por favor, preencha todos os campos obrigatórios. (*)", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (!PodeSalvarRepasse(_repasseContratoVisualizar)) return;
            if (!ValidarTestemunhas(out var testemunhas, TxtContratoTestemunha1Visualizar, TxtContratoTestemunha2Visualizar, TxtContratoTestemunha3Visualizar)) return;

            if (!ModalidadeEhFiador(modalidadeSelecionada))
            {
                fiadorId = null;
                fiador2Id = null;
            }

            if (!ModalidadeEhSeguroFianca(modalidadeSelecionada))
            {
                proposta = null;
                apolice = null;
            }
            else
            {
                proposta = string.IsNullOrWhiteSpace(proposta) ? null : proposta;
                apolice = string.IsNullOrWhiteSpace(apolice) ? null : apolice;
            }

            if (!int.TryParse(TxtContratoPrazoMesesVisualizar.Text, out int prazo))
            {
                MessageBox.Show("Prazo inválido. Utilize apenas números.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!int.TryParse(TxtContratoVencimentoVisualizar.Text, out int vencimento) || (vencimento < 1 || vencimento > 31))
            {
                MessageBox.Show("Vencimento inválido. Utilize apenas números de 1 a 31.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!decimal.TryParse(valorContratoTexto, NumberStyles.Number, CultureInfo.CurrentCulture, out var valorContrato))
            {
                MessageBox.Show("Valor do contrato inválido. Utilize apenas números.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (string.IsNullOrEmpty(nomeContrato) ||
                !tipoContratoId.HasValue ||
                !modalidadeId.HasValue ||
                !objetoId.HasValue ||
                !proprietarioId.HasValue ||
                !imovelId.HasValue ||
                !locatario1Id.HasValue ||
                inicio == null)
            {
                MessageBox.Show("Por favor, preencha todos os campos obrigatórios.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!ConfirmarProprietarioRepasse(_repasseContratoVisualizar, proprietarioId)) return;
            try
            {
                ContratoDTO contratoAtualizado = new ContratoDTO
                {
                    Id = contratoSelecionado.Id,
                    Nome = nomeContrato,
                    Cadastrador = new UsuarioDAO { Id = UsuarioLogado.Id },
                    TipoContrato = new TipoContratoDAO { Id = tipoContratoId.Value },
                    ModalidadeContrato = new ModalidadeContratoDAO { Id = modalidadeId.Value },
                    ObjetoContrato = new ObjetoContratoDAO { Id = objetoId.Value },
                    Proprietario = new ClienteDAO { Id = proprietarioId.Value },
                    Imovel = new ImovelDAO { Id = imovelId.Value },
                    Contratante1 = new ClienteDAO { Id = locatario1Id.Value },
                    Contratante2 = locatario2Id.HasValue ? new ClienteDAO { Id = locatario2Id.Value } : null,
                    Contratante3 = locatario3Id.HasValue ? new ClienteDAO { Id = locatario3Id.Value } : null,
                    Contratante4 = locatario4Id.HasValue ? new ClienteDAO { Id = locatario4Id.Value } : null,
                    Fiador = fiadorId.HasValue ? new ClienteDAO { Id = fiadorId.Value } : null,
                    Fiador2 = fiador2Id.HasValue ? new ClienteDAO { Id = fiador2Id.Value } : null,
                    ValorContrato = valorContrato,
                    RepasseAutomatico = _administradorRepasse && _repasseContratoVisualizar.Automatico,
                    ContaRepasse1 = _administradorRepasse ? _repasseContratoVisualizar.Conta1 : null,
                    ContaRepasse2 = _administradorRepasse ? _repasseContratoVisualizar.Conta2 : null,
                    DataInicioVigencia = inicio.Value,
                    PrazoMeses = prazo,
                    Vencimento = vencimento,
                    PropostaSegFianca = proposta,
                    ApoliceSegFianca = apolice,
                    Testemunha1 = testemunhas[0],
                    Testemunha2 = testemunhas[1],
                    Testemunha3 = testemunhas[2]
                };

                await contratoAtualizado.AtualizarContrato(contratoSelecionado.Id, HttpClientFixo);

                MessageBox.Show("Contrato atualizado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

                ContratoModalOverlayVisualizar.Visibility = Visibility.Hidden;

                await AdicionarItensGridContratos();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao atualizar contrato: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnVisualizarContrato_Click(object sender, RoutedEventArgs e)
        {
            if (ContratosDataGrid.SelectedItem is not ContratoDAO contratoSelecionadoGrid)
            {
                MessageBox.Show("Selecione um contrato para visualizar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                await AtualizarPermissaoRepasseAsync();
                var contratoSelecionado = await ContratoDAO.GetContratoPorId(contratoSelecionadoGrid.Id, HttpClientFixo);
                if (contratoSelecionado == null)
                {
                    MessageBox.Show("Contrato não encontrado.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                await CarregarCombosContratoVisualizarAsync();

                TxtContratoNomeVisualizar.Text = contratoSelecionado.Nome;

                ComboTipoContratoVisualizar.SelectedValue = contratoSelecionado.TipoContrato?.Id ?? contratoSelecionado.TipoContratoId;
                ComboModalidadeContratoVisualizar.SelectedValue = contratoSelecionado.ModalidadeContrato?.Id ?? contratoSelecionado.ModalidadeContratoId;
                ComboObjetoContratoVisualizar.SelectedValue = contratoSelecionado.ObjetoContrato?.Id ?? contratoSelecionado.ObjetoContratoId;
                ComboContratoProprietarioVisualizar.SelectedValue = contratoSelecionado.Proprietario?.Id ?? contratoSelecionado.ProprietarioId;
                ComboContratoImovelVisualizar.SelectedValue = contratoSelecionado.Imovel?.Id ?? contratoSelecionado.ImovelId;
                ComboContratoContratante1Visualizar.SelectedValue = contratoSelecionado.Contratante1?.Id ?? contratoSelecionado.Contratante1Id;
                ComboContratoContratante2Visualizar.SelectedValue = contratoSelecionado.Contratante2?.Id ?? contratoSelecionado.Contratante2Id;
                ComboContratoContratante3Visualizar.SelectedValue = contratoSelecionado.Contratante3?.Id ?? contratoSelecionado.Contratante3Id;
                ComboContratoContratante4Visualizar.SelectedValue = contratoSelecionado.Contratante4?.Id ?? contratoSelecionado.Contratante4Id;
                ComboContratoFiadorVisualizar.SelectedValue = contratoSelecionado.Fiador?.Id ?? contratoSelecionado.FiadorId;
                var comboContratoFiador2Visualizar = ObterComboContratoFiador2Visualizar();
                if (comboContratoFiador2Visualizar != null)
                {
                    comboContratoFiador2Visualizar.SelectedValue = contratoSelecionado.Fiador2?.Id ?? contratoSelecionado.Fiador2Id;
                }

                if (ComboTipoContratoVisualizar.SelectedItem == null) ComboTipoContratoVisualizar.Text = contratoSelecionado.TipoContrato?.Nome;
                if (ComboModalidadeContratoVisualizar.SelectedItem == null) ComboModalidadeContratoVisualizar.Text = contratoSelecionado.ModalidadeContrato?.Nome;
                if (ComboObjetoContratoVisualizar.SelectedItem == null) ComboObjetoContratoVisualizar.Text = contratoSelecionado.ObjetoContrato?.Nome;
                if (ComboContratoProprietarioVisualizar.SelectedItem == null) ComboContratoProprietarioVisualizar.Text = contratoSelecionado.Proprietario?.Nome;
                if (ComboContratoImovelVisualizar.SelectedItem == null) ComboContratoImovelVisualizar.Text = contratoSelecionado.Imovel?.Logradouro;
                if (ComboContratoContratante1Visualizar.SelectedItem == null) ComboContratoContratante1Visualizar.Text = contratoSelecionado.Contratante1?.Nome;
                if (ComboContratoContratante2Visualizar.SelectedItem == null) ComboContratoContratante2Visualizar.Text = contratoSelecionado.Contratante2?.Nome;
                if (ComboContratoContratante3Visualizar.SelectedItem == null) ComboContratoContratante3Visualizar.Text = contratoSelecionado.Contratante3?.Nome;
                if (ComboContratoContratante4Visualizar.SelectedItem == null) ComboContratoContratante4Visualizar.Text = contratoSelecionado.Contratante4?.Nome;
                if (ComboContratoFiadorVisualizar.SelectedItem == null) ComboContratoFiadorVisualizar.Text = contratoSelecionado.Fiador?.Nome;
                if (comboContratoFiador2Visualizar != null && comboContratoFiador2Visualizar.SelectedItem == null) comboContratoFiador2Visualizar.Text = contratoSelecionado.Fiador2?.Nome;

                DpContratoDataInicioVisualizar.SelectedDate = contratoSelecionado.DataInicioVigencia;
                TxtContratoPrazoMesesVisualizar.Text = contratoSelecionado.PrazoMeses.ToString();
                TxtContratoValorVisualizar.Text = contratoSelecionado.ValorContrato.ToString(CultureInfo.CurrentCulture);
                TxtContratoVencimentoVisualizar.Text = contratoSelecionado.Vencimento.ToString();
                TxtContratoPropostaSegFiancaVisualizar.Text = contratoSelecionado.PropostaSegFianca;
                TxtContratoApoliceSegFiancaVisualizar.Text = contratoSelecionado.ApoliceSegFianca;
                TxtContratoTestemunha1Visualizar.Text = contratoSelecionado.Testemunha1;
                TxtContratoTestemunha2Visualizar.Text = contratoSelecionado.Testemunha2;
                TxtContratoTestemunha3Visualizar.Text = contratoSelecionado.Testemunha3;
                _proprietarioContratoVisualizado = contratoSelecionado.Proprietario?.Id ?? contratoSelecionado.ProprietarioId;
                _repasseContratoVisualizar = new ConfiguracaoRepasseTela { Automatico = contratoSelecionado.RepasseAutomatico, Conta1 = contratoSelecionado.ContaRepasse1, Conta2 = contratoSelecionado.ContaRepasse2, ProprietarioRevisadoId = _proprietarioContratoVisualizado };

                AtualizarFiltroProprietarioImovelVisualizar(true);
                AtualizarFiltroContratantesVisualizar();
                AtualizarPermissoesModalidadeVisualizar();

                _idContratoVisualizado = contratoSelecionado.Id;
                AtualizarEstadoAutentique(contratoSelecionado);
                ContratoModalOverlayVisualizar.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar contrato: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AtualizarEstadoAutentique(ContratoDAO contrato)
        {
            var estado = contrato.EnvioAutentiqueEmAndamento
                ? "Envio em andamento ou pendente de conciliação"
                : string.IsNullOrWhiteSpace(contrato.IdDocumentoAutentique) ? "Ainda não enviado" : "Documento vinculado";
            TxtEstadoAutentique.Text = $"Autentique: {estado}" +
                (string.IsNullOrWhiteSpace(contrato.IdDocumentoAutentique) ? string.Empty : $" — ID: {contrato.IdDocumentoAutentique}");
            TxtEstadoAutentique.ToolTip = TxtEstadoAutentique.Text;
        }

        private async void BtnBaixarContratoAutentique_Click(object sender, RoutedEventArgs e)
        {
            if (!_idContratoVisualizado.HasValue)
            {
                MessageBox.Show("Selecione um contrato para baixar.", "Contrato da Autentique", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var contratoId = _idContratoVisualizado.Value;
            BtnBaixarContratoAutentique.IsEnabled = false;
            BtnConsultarDocumentosAutentique.IsEnabled = false;
            BtnEnviarContratoAssinatura.IsEnabled = false;
            BtnFecharModalContratosVisualizar.IsEnabled = false;
            BtnSalvarContratoVisualizar.IsEnabled = false;
            TxtProgressoDownloadAutentique.Visibility = Visibility.Visible;
            try
            {
                var pdf = await new Imob.Services.AutentiqueService().BaixarDocumentoAsync(HttpClientFixo, contratoId);
                TxtProgressoDownloadAutentique.Text = "Escolha onde salvar o arquivo.";
                var dialogo = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Salvar contrato da Autentique",
                    Filter = "Documento PDF (*.pdf)|*.pdf",
                    DefaultExt = ".pdf",
                    AddExtension = true,
                    FileName = $"contrato-{contratoId}-assinado.pdf",
                    OverwritePrompt = true
                };
                if (dialogo.ShowDialog(this) != true) return;
                TxtProgressoDownloadAutentique.Text = "Salvando contrato...";
                await File.WriteAllBytesAsync(dialogo.FileName, pdf);
                MessageBox.Show("Contrato salvo com sucesso. O arquivo disponível não confirma que todas as assinaturas foram concluídas.", "Contrato da Autentique", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                MessageBox.Show("Não foi possível baixar ou salvar o contrato: " + ex.Message, "Contrato da Autentique", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                TxtProgressoDownloadAutentique.Visibility = Visibility.Collapsed;
                TxtProgressoDownloadAutentique.Text = "Baixando contrato...";
                BtnBaixarContratoAutentique.IsEnabled = true;
                BtnConsultarDocumentosAutentique.IsEnabled = true;
                BtnEnviarContratoAssinatura.IsEnabled = true;
                BtnFecharModalContratosVisualizar.IsEnabled = true;
                BtnSalvarContratoVisualizar.IsEnabled = true;
            }
        }

        private async void BtnConsultarDocumentosAutentique_Click(object sender, RoutedEventArgs e)
        {
            if (!_idContratoVisualizado.HasValue)
            {
                MessageBox.Show("Selecione um contrato para consultar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            BtnConsultarDocumentosAutentique.IsEnabled = false;
            BtnEnviarContratoAssinatura.IsEnabled = false;
            BtnBaixarContratoAutentique.IsEnabled = false;
            BtnFecharModalContratosVisualizar.IsEnabled = false;
            BtnSalvarContratoVisualizar.IsEnabled = false;
            try
            {
                var contrato = await ContratoDAO.GetContratoPorId(_idContratoVisualizado.Value, HttpClientFixo);
                if (contrato == null || contrato.Id != _idContratoVisualizado.Value)
                    throw new InvalidOperationException("Contrato não encontrado.");
                var documentos = await new Imob.Services.AutentiqueService().ObterDocumentosAsync(HttpClientFixo, contrato.Id);
                AtualizarEstadoAutentique(contrato);
                new Imob.Views.Modals.DocumentosAutentiqueWindow(contrato, documentos) { Owner = this }.ShowDialog();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao consultar registros de assinatura: " + ex.Message, "Assinatura", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnConsultarDocumentosAutentique.IsEnabled = true;
                BtnEnviarContratoAssinatura.IsEnabled = true;
                BtnBaixarContratoAutentique.IsEnabled = true;
                BtnFecharModalContratosVisualizar.IsEnabled = true;
                BtnSalvarContratoVisualizar.IsEnabled = true;
            }
        }

        private async void BtnEnviarContratoAssinatura_Click(object sender, RoutedEventArgs e)
        {
            if (!_idContratoVisualizado.HasValue)
            {
                MessageBox.Show("Selecione um contrato para enviar.", "Atenção", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            BtnEnviarContratoAssinatura.IsEnabled = false;
            BtnConsultarDocumentosAutentique.IsEnabled = false;
            BtnBaixarContratoAutentique.IsEnabled = false;
            BtnFecharModalContratosVisualizar.IsEnabled = false;
            BtnSalvarContratoVisualizar.IsEnabled = false;
            var tentativaDeEnvio = false;
            try
            {
                var contrato = await ContratoDAO.GetContratoPorId(_idContratoVisualizado.Value, HttpClientFixo);
                if (contrato == null || contrato.Id != _idContratoVisualizado.Value)
                    throw new InvalidOperationException("O contrato selecionado não foi encontrado na resposta da API.");

                AtualizarEstadoAutentique(contrato);
                var signatarios = Imob.Services.AutentiqueService.ObterSignatarios(contrato);
                var destinatarios = string.Join("\n", signatarios.Select(s => $"• {s.Nome} — {s.Email.Trim()}"));
                var testemunhas = new[] { contrato.Testemunha1, contrato.Testemunha2, contrato.Testemunha3 }
                    .Where(email => !string.IsNullOrWhiteSpace(email)).Select(email => email.Trim());
                var listaTestemunhas = string.Join("\n", testemunhas.Select(email => $"• {email}"));
                if (string.IsNullOrEmpty(listaTestemunhas)) listaTestemunhas = "Nenhuma";
                var confirmacao = MessageBox.Show(
                    $"Será enviado o contrato salvo \"{contrato.Nome}\" para assinatura por e-mail:\n\n{destinatarios}\n\nTestemunhas adicionadas pela API:\n{listaTestemunhas}\n\n" +
                    "Alterações não salvas não serão incluídas. Documentos reais podem consumir créditos. Deseja continuar?",
                    "Enviar para assinatura", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (confirmacao != MessageBoxResult.Yes)
                    return;

                var pdf = new GeradorContratoPdf().GerarContratoLocacao(contrato);
                tentativaDeEnvio = true;
                var resultado = await new Imob.Services.AutentiqueService().EnviarAsync(HttpClientFixo, contrato, pdf, signatarios);
                var ambiente = resultado.Value<bool>("sandbox") ? "sandbox" : "produção";
                var documento = resultado["documento"] as Newtonsoft.Json.Linq.JObject;
                var id = documento?["id"]?.ToString() ?? documento?["Id"]?.ToString();
                var identificacao = string.IsNullOrWhiteSpace(id) ? string.Empty : $"\nIdentificador: {id}";
                TxtEstadoAutentique.Text = $"Autentique: documento criado — ID: {id}";
                TxtEstadoAutentique.ToolTip = TxtEstadoAutentique.Text;
                MessageBox.Show($"Documento criado na Autentique ({ambiente}).{identificacao}", "Assinatura", MessageBoxButton.OK, MessageBoxImage.Information);
                try
                {
                    var atualizado = await ContratoDAO.GetContratoPorId(contrato.Id, HttpClientFixo);
                    if (atualizado == null || atualizado.Id != contrato.Id)
                        throw new InvalidOperationException("Contrato não encontrado na resposta da API.");
                    AtualizarEstadoAutentique(atualizado);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Documento criado, mas não foi possível atualizar o estado do contrato: " + ex.Message + "\nConsulte os registros antes de qualquer novo envio.", "Assinatura", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                if (tentativaDeEnvio)
                {
                    TxtEstadoAutentique.Text = "Autentique: envio não confirmado — consulte os registros";
                    TxtEstadoAutentique.ToolTip = TxtEstadoAutentique.Text;
                }
                MessageBox.Show("Não foi possível enviar o contrato para assinatura: " + ex.Message, "Assinatura", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnEnviarContratoAssinatura.IsEnabled = true;
                BtnConsultarDocumentosAutentique.IsEnabled = true;
                BtnBaixarContratoAutentique.IsEnabled = true;
                BtnFecharModalContratosVisualizar.IsEnabled = true;
                BtnSalvarContratoVisualizar.IsEnabled = true;
            }
        }

        private void BtnGerarContratoVisualizar_Click(object sender, RoutedEventArgs e)
        {
            GeradorContratoPdf gerador = new GeradorContratoPdf();
            ContratoDAO contratoSelecionado = ContratosDataGrid.SelectedItem as ContratoDAO;

            try
            {
                MessageBox.Show("Em andamento", "Aguarde", MessageBoxButton.OK, MessageBoxImage.Information);
                gerador.CriarContratoLocacao(contratoSelecionado);

            } catch (Exception ex)
            {
                MessageBox.Show("Erro ao gerar contrato: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }
    }
}
