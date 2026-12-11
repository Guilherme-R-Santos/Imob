using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Imob.Views
{
    internal sealed class ValidacaoCadastroPessoa
    {
        private readonly FrameworkElement modal;
        private readonly Control[] campos;
        private readonly TextBox documento;
        private readonly bool edicao;
        private readonly Dictionary<Control, TextBlock> rotulos = new();
        private readonly Dictionary<Control, bool> preenchidoNaSessao = new();
        private readonly Dictionary<Control, Adorner> marcacoes = new();
        private string documentoInicial;

        public ValidacaoCadastroPessoa(FrameworkElement modal, bool edicao, TextBox nome, TextBox documento,
            TextBox nacionalidade, TextBox estadoCivil, TextBox email, DatePicker nascimento)
            : this(modal, edicao, new Control[] { nome, documento, nacionalidade, estadoCivil, email, nascimento })
        {
            this.documento = documento;
        }

        public ValidacaoCadastroPessoa(FrameworkElement modal, bool edicao, params Control[] campos)
        {
            this.modal = modal;
            this.edicao = edicao;
            this.campos = campos;
            foreach (var campo in campos)
            {
                var grade = campo.Parent as Grid ?? throw new InvalidOperationException("Campo obrigatório fora da grade esperada.");
                var rotulo = grade.Children.OfType<TextBlock>().Single(item =>
                    Grid.GetColumn(item) == Grid.GetColumn(campo) && Grid.GetRow(item) == Grid.GetRow(campo) - 1);
                if (!rotulo.Text.EndsWith("*", StringComparison.Ordinal)) rotulo.Text += "*";
                rotulos.Add(campo, rotulo);
                if (campo is TextBox texto) texto.TextChanged += AoAlterar;
                else if (campo is DatePicker data) data.SelectedDateChanged += AoAlterarData;
            }
            modal.IsVisibleChanged += AoAlterarVisibilidade;
        }

        private static bool Vazio(Control campo) => campo switch
        {
            TextBox texto => string.IsNullOrWhiteSpace(texto.Text),
            DatePicker data => !data.SelectedDate.HasValue,
            _ => throw new InvalidOperationException("Tipo de campo não suportado.")
        };

        private void AoAlterarVisibilidade(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (modal.IsVisible)
            {
                preenchidoNaSessao.Clear();
                foreach (var campo in campos) preenchidoNaSessao[campo] = !Vazio(campo);
                documentoInicial = documento?.Text;
            }
            else
            {
                foreach (var campo in campos) Limpar(campo);
                preenchidoNaSessao.Clear();
            }
        }

        private void AoAlterar(object sender, TextChangedEventArgs e) => Atualizar((Control)sender);
        private void AoAlterarData(object sender, SelectionChangedEventArgs e) => Atualizar((Control)sender);

        private void Atualizar(Control campo)
        {
            if (!modal.IsVisible) return;
            if (!Vazio(campo))
            {
                preenchidoNaSessao[campo] = true;
                Limpar(campo);
            }
        }

        public bool Validar()
        {
            bool faltando = false;
            foreach (var campo in campos)
            {
                if (Vazio(campo) && (!edicao || preenchidoNaSessao.GetValueOrDefault(campo)))
                {
                    faltando = true;
                    Sinalizar(campo);
                }
            }
            if (faltando)
            {
                MessageBox.Show("Por favor, preencha os campos obrigatórios. (*)", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (documento != null && !Vazio(documento) && (!edicao || documento.Text != documentoInicial))
            {
                var texto = documento.Text.Trim();
                var digitos = texto.Count(c => c >= '0' && c <= '9');
                if ((digitos != 11 && digitos != 14) || texto.Any(c => !(c >= '0' && c <= '9') && c != '.' && c != '-' && c != '/'))
                {
                    Sinalizar(documento);
                    MessageBox.Show("Informe um CPF com 11 dígitos ou um CNPJ com 14 dígitos.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }
            return true;
        }

        private void Sinalizar(Control campo)
        {
            if (marcacoes.ContainsKey(campo)) return;
            var camada = AdornerLayer.GetAdornerLayer(campo) ?? throw new InvalidOperationException("Não foi possível sinalizar o campo obrigatório.");
            var adorno = new ContornoErro(campo);
            camada.Add(adorno);
            marcacoes.Add(campo, adorno);
            rotulos[campo].SetCurrentValue(TextBlock.ForegroundProperty, Brushes.Firebrick);
        }

        private void Limpar(Control campo)
        {
            if (!marcacoes.Remove(campo, out var adorno)) return;
            AdornerLayer.GetAdornerLayer(campo)?.Remove(adorno);
            rotulos[campo].ClearValue(TextBlock.ForegroundProperty);
        }

        private sealed class ContornoErro : Adorner
        {
            public ContornoErro(UIElement elemento) : base(elemento) { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext desenho)
            {
                var retangulo = new Rect(1, 1, Math.Max(0, AdornedElement.RenderSize.Width - 2), Math.Max(0, AdornedElement.RenderSize.Height - 2));
                desenho.DrawRoundedRectangle(null, new Pen(Brushes.Firebrick, 2), retangulo, 5, 5);
            }
        }
    }
}
