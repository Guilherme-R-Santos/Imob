using System.ComponentModel;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Imob.Services;

namespace Imob.Views.Modals
{
    public class AcessoWindow : Window
    {
        private readonly HttpClient _client;
        private readonly bool _criacao;
        private readonly TextBox _nome, _email, _login, _telefone, _descricao;
        private readonly Button _enviar;
        private bool _enviando;

        public AcessoWindow(Window owner, HttpClient client, bool criacao)
        {
            Owner = owner;
            _client = client;
            _criacao = criacao;
            Title = criacao ? "Solicitar novo acesso" : "Solicitar recuperação de senha";
            Width = 540;
            Height = 720;
            MinWidth = 340;
            MinHeight = 350;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            TamanhoJanela.AjustarAoProprietario(this);
            FontFamily = new FontFamily("Segoe UI");
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFF9F3"));
            var painel = new StackPanel { Margin = new Thickness(30) };
            painel.Children.Add(new TextBlock { Text = Title, FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#C65A0B")), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            painel.Children.Add(new TextBlock { Text = "Informe seus dados para análise. Não inclua senha na descrição.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) });
            _nome = Campo(painel, "Nome *", 150);
            _email = Campo(painel, "E-mail *", 254);
            _login = Campo(painel, "Login *", 100);
            _telefone = Campo(painel, "Telefone (opcional)", 30);
            _descricao = Campo(painel, "Descrição (opcional)", 2000, true);
            _enviar = new Button { Content = "ENVIAR SOLICITAÇÃO", Height = 46, Margin = new Thickness(0, 8, 0, 0), Style = (Style)owner.FindResource("ModernButton") };
            _enviar.Click += Enviar_Click;
            painel.Children.Add(_enviar);
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = painel };
        }

        private TextBox Campo(Panel painel, string rotulo, int limite, bool multiline = false)
        {
            painel.Children.Add(new TextBlock { Text = rotulo, Style = (Style)Owner.FindResource("ModernLabel") });
            var campo = new TextBox { MaxLength = limite, Margin = new Thickness(0, 0, 0, 12), Style = (Style)Owner.FindResource("ModernTextBox") };
            if (multiline)
            {
                campo.Height = 90;
                campo.AcceptsReturn = true;
                campo.TextWrapping = TextWrapping.Wrap;
                campo.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            painel.Children.Add(campo);
            return campo;
        }

        private async void Enviar_Click(object sender, RoutedEventArgs e)
        {
            if (_enviando) return;
            var dados = new SolicitacaoAcesso { Nome = _nome.Text, Email = _email.Text, Login = _login.Text, Telefone = _telefone.Text, Descricao = _descricao.Text };
            _enviando = true;
            _enviar.IsEnabled = false;
            try
            {
                var erro = await AcessoService.SolicitarAsync(_client, dados, _criacao);
                if (erro != null) { MessageBox.Show(this, erro, Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                MessageBox.Show(this, "Solicitação recebida para análise. O administrador fará contato por fora.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                _enviando = false;
                Close();
            }
            finally { _enviando = false; _enviar.IsEnabled = true; }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_enviando) e.Cancel = true;
            base.OnClosing(e);
        }
    }
}
