# xaml_abi.h üretici

`native/LockScreen/xaml_abi.h`, Windows'un XAML arayüzlerinin ABI (vtable) tanımlarıdır. Elle yazılmaz:
Microsoft'un `Windows.winmd` meta verisinden (ör. [windows-rs](https://github.com/microsoft/windows-rs) deposundaki
`crates/libs/default/Windows.winmd`) bu araçla üretilir. Böylece GUID'ler ve yöntem sırası birebir doğrudur.

    dotnet run -c Release -- Windows.winmd Windows.UI.Xaml.IWindowStatics Windows.UI.Xaml.IWindow \
      Windows.UI.Xaml.Media.IVisualTreeHelperStatics Windows.UI.Xaml.IFrameworkElement Windows.UI.Xaml.IUIElement \
      Windows.UI.Xaml.Controls.ITextBlock Windows.UI.Xaml.Media.ITranslateTransform Windows.UI.Xaml.Media.IGeneralTransform \
      Windows.UI.Xaml.Media.IFontFamilyFactory Windows.UI.Xaml.Media.ITransform Windows.UI.Xaml.IDependencyObject \
      > ../LockScreen/xaml_abi.h
