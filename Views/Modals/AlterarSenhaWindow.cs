using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Imob.Views.Modals
{
    public class AlterarSenhaWindow : Window
    {
        private readonly Func<string, string, string, Task<string>> _alterar;
        private readonly PasswordBox _atual, _nova, _confirmacao;
        private readonly Button _enviar;
        private bool _enviando;

        public AlterarSenhaWindow(Window owner, Func<string, string, string, Task<string>> alterar)
        {
            Owner = owner;
            _alterar = alterar;
            Title = "Alterar minha senha";
            Width = 480;
            Height = 470;
            MinWidth = 340;
            MinHeight = 300;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            TamanhoJanela.AjustarAoProprietario(this);
            FontFamily = new FontFamily("Segoe UI");
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFF9F3"));
            var painel = new StackPanel { Margin = new Thickness(30) };
            painel.Children.Add(new TextBlock { Text = Title, FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#C65A0B")), Margin = new Thickness(0, 0, 0, 12) });
            painel.Children.Add(new TextBlock { Text = "Use de 8 a 20 caracteres, incluindo maiúscula, minúscula, número e caractere especial.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) });
            _atual = Campo(painel, "Senha atual");
            _nova = Campo(painel, "Nova senha");
            _confirmacao = Campo(painel, "Confirmar nova senha");
            _enviar = new Button { Content = "ALTERAR SENHA", Height = 46, Margin = new Thickness(0, 8, 0, 0), Style = (Style)owner.FindResource("ModernButton") };
            _enviar.Click += Enviar_Click;
            painel.Children.Add(_enviar);
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = painel };
        }

        private PasswordBox Campo(Panel painel, string rotulo)
        {
            painel.Children.Add(new TextBlock { Text = rotulo, Style = (Style)Owner.FindResource("ModernLabel") });
            var campo = new PasswordBox { Margin = new Thickness(0, 0, 0, 12), Style = (Style)Owner.FindResource("ModernPasswordBox") };
            painel.Children.Add(campo);
            return campo;
        }

        private async void Enviar_Click(object sender, RoutedEventArgs e)
        {
            if (_enviando) return;
            _enviando = true;
            _enviar.IsEnabled = false;
            try
            {
                var erro = await _alterar(_atual.Password, _nova.Password, _confirmacao.Password);
                if (erro != null) { MessageBox.Show(this, erro, Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                _atual.Clear(); _nova.Clear(); _confirmacao.Clear();
                MessageBox.Show(this, "Senha alterada. A sessão atual continua válida até expirar; entre novamente com a nova senha quando necessário. Outras sessões não são encerradas automaticamente.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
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
