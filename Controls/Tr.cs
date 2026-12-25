using System;
using System.Windows.Markup;

namespace StreamDak.Controls;

/// <summary>Texte de l'interface traduit, en XAML : <c>Text="{l:Tr 'Fermer'}"</c> (voir <see cref="Loc"/>).</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class Tr : MarkupExtension
{
    /// <summary>Texte français, qui sert de clé.</summary>
    [ConstructorArgument("text")]
    public string Text { get; set; }

    /// <summary>Crée l'extension pour un texte français.</summary>
    public Tr(string text) { Text = text; }

    /// <inheritdoc/>
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Text);
}
