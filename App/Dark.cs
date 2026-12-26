using System.Windows;
using System.Windows.Controls;
partial class Dashboard
{
    ContextMenu DarkMenu(Button target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Resources.MergedDictionaries.Add(Resources);
        menu.Style = (Style)Resources[typeof(ContextMenu)];
        menu.ItemContainerStyle = (Style)Resources[typeof(MenuItem)];
        return menu;
    }
    const string darkTemplates = """
<Style TargetType="ContextMenu">
 <Setter Property="Foreground" Value="#F8FAFC"/><Setter Property="Background" Value="#151823"/>
 <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ContextMenu">
 <Border Background="{TemplateBinding Background}" CornerRadius="11" BorderThickness="1" BorderBrush="#292D3D" Padding="5">
 <ScrollViewer MaxHeight="480" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled"><ItemsPresenter KeyboardNavigation.DirectionalNavigation="Cycle"/></ScrollViewer>
 </Border></ControlTemplate></Setter.Value></Setter>
</Style>
<Style TargetType="MenuItem">
 <Setter Property="Foreground" Value="#F8FAFC"/><Setter Property="Template"><Setter.Value>
 <ControlTemplate TargetType="MenuItem"><Border x:Name="Box" Padding="12,9" Background="Transparent" CornerRadius="7" BorderThickness="1" BorderBrush="Transparent">
 <DockPanel><Path x:Name="Mark" Visibility="Collapsed" Data="M 1,6 L 5,10 L 13,1" Stroke="#A78BFA" StrokeThickness="2" Margin="0,3,9,0"/><ContentPresenter ContentSource="Header" RecognizesAccessKey="True"/></DockPanel>
 </Border><ControlTemplate.Triggers>
 <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Box" Property="Background" Value="#252B40"/></Trigger>
 <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Box" Property="BorderBrush" Value="#A78BFA"/></Trigger>
 <Trigger Property="IsChecked" Value="True"><Setter TargetName="Mark" Property="Visibility" Value="Visible"/></Trigger>
 </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
</Style>
<ControlTemplate x:Key="Check" TargetType="ToggleButton">
 <Border Background="Transparent" BorderBrush="Transparent" BorderThickness="1" CornerRadius="5" x:Name="Outline" Padding="2">
 <DockPanel><Border x:Name="Box" Width="18" Height="18" BorderThickness="1" BorderBrush="#64748B" Background="#151823" CornerRadius="5" Margin="0,0,9,0">
 <Path x:Name="Mark" Visibility="Collapsed" Data="M 0,5 L 4,9 L 12,0" Stroke="White" StrokeThickness="2" VerticalAlignment="Center" HorizontalAlignment="Center"/>
 </Border><ContentPresenter VerticalAlignment="Center" RecognizesAccessKey="True"/></DockPanel></Border>
 <ControlTemplate.Triggers>
 <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Box" Property="BorderBrush" Value="#C4B5FD"/></Trigger>
 <Trigger Property="IsChecked" Value="True"><Setter TargetName="Box" Property="Background" Value="#8B5CF6"/><Setter TargetName="Mark" Property="Visibility" Value="Visible"/></Trigger>
 <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Outline" Property="BorderBrush" Value="#B79AFF"/></Trigger>
 <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".55"/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>
<Style TargetType="CheckBox"><Setter Property="Foreground" Value="#F8FAFC"/><Setter Property="Template" Value="{StaticResource Check}"/></Style>
<Style TargetType="RadioButton"><Setter Property="Foreground" Value="#F8FAFC"/><Setter Property="Template" Value="{StaticResource Check}"/></Style>
<Style TargetType="ToggleButton"><Setter Property="Foreground" Value="#F8FAFC"/><Setter Property="Template" Value="{StaticResource Check}"/></Style>
<Style TargetType="Expander">
 <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Expander">
 <StackPanel>
 <ToggleButton IsChecked="{Binding IsExpanded,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}" Foreground="{TemplateBinding Foreground}" Content="{TemplateBinding Header}">
 <ToggleButton.Template><ControlTemplate TargetType="ToggleButton">
 <Border x:Name="Box" Background="Transparent" CornerRadius="7" BorderBrush="Transparent" BorderThickness="1" Padding="7">
 <DockPanel><Path x:Name="Arrow" Data="M0,0 L5,5 L10,0" Stroke="#A78BFA" StrokeThickness="2" VerticalAlignment="Center" Margin="0,0,12,0" RenderTransformOrigin=".5,.5"/>
 <ContentPresenter RecognizesAccessKey="True"/></DockPanel></Border>
 <ControlTemplate.Triggers>
 <Trigger Property="IsChecked" Value="True"><Setter TargetName="Arrow" Property="RenderTransform"><Setter.Value><RotateTransform Angle="180"/></Setter.Value></Setter></Trigger>
 <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Box" Property="Background" Value="#252B40"/></Trigger>
 <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Box" Property="BorderBrush" Value="#8B5CF6"/></Trigger>
 </ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template></ToggleButton>
 <ContentPresenter x:Name="Details" Visibility="Collapsed" Margin="6,8,6,0"/>
 </StackPanel><ControlTemplate.Triggers><Trigger Property="IsExpanded" Value="True"><Setter TargetName="Details" Property="Visibility" Value="Visible"/></Trigger></ControlTemplate.Triggers>
 </ControlTemplate></Setter.Value></Setter>
</Style>
<Style TargetType="ToolTip"><Setter Property="Foreground" Value="#F8FAFC"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToolTip"><Border Background="#151823" BorderBrush="#292D3D" BorderThickness="1" Padding="12,8" CornerRadius="8"><ContentPresenter/></Border></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType="Popup"><Setter Property="AllowsTransparency" Value="True"/><Setter Property="PopupAnimation" Value="Fade"/></Style>
<Style TargetType="ListBox"><Setter Property="Foreground" Value="#F8FAFC"/><Setter Property="Background" Value="#151823"/><Setter Property="BorderBrush" Value="#292D3D"/></Style>
<Style TargetType="ListBoxItem"><Setter Property="Foreground" Value="#F8FAFC"/><Setter Property="Background" Value="#151823"/><Setter Property="Padding" Value="8"/></Style>
<Style TargetType="DataGrid"><Setter Property="Background" Value="#151823"/><Setter Property="Foreground" Value="#F8FAFC"/><Setter Property="BorderBrush" Value="#292D3D"/></Style>
<Style TargetType="DataGridCell"><Setter Property="BorderBrush" Value="Transparent"/><Style.Triggers><Trigger Property="IsSelected" Value="True"><Setter Property="Background" Value="#473579"/><Setter Property="Foreground" Value="White"/></Trigger><Trigger Property="IsKeyboardFocused" Value="True"><Setter Property="BorderBrush" Value="#A78BFA"/></Trigger></Style.Triggers></Style>
""";
}
