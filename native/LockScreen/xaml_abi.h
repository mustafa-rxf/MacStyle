// Windows.winmd'den otomatik üretildi (native/gen). Elle değiştirmeyin.
#pragma once
#include <inspectable.h>
#include <winstring.h>
namespace xabi {
struct Size { FLOAT Width, Height; };
struct Point { FLOAT X, Y; };
struct Rect { FLOAT X, Y, Width, Height; };
struct FontWeight { UINT16 Weight; };
struct Thickness { DOUBLE Left, Top, Right, Bottom; };
struct Color { BYTE A, R, G, B; };

// Windows.UI.Xaml.IWindowStatics
struct IWindowStatics : public IInspectable {
    static constexpr GUID iid = {0x93328409, 0x4EA1, 0x4AFA, {0x83, 0xDC, 0x0C, 0x4E, 0x73, 0xE8, 0x8B, 0xB1}}; // 93328409-4EA1-4AFA-83DC-0C4E73E88BB1
    virtual HRESULT STDMETHODCALLTYPE get_Current(IInspectable** result) = 0;
};

// Windows.UI.Xaml.IWindow
struct IWindow : public IInspectable {
    static constexpr GUID iid = {0x3276167D, 0xC9F6, 0x462D, {0x9D, 0xE2, 0xAE, 0x4C, 0x1F, 0xD8, 0xC2, 0xE5}}; // 3276167D-C9F6-462D-9DE2-AE4C1FD8C2E5
    virtual HRESULT STDMETHODCALLTYPE get_Bounds(Rect* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Visible(boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Content(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Content(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_CoreWindow(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Dispatcher(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_Activated(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_Activated(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_Closed(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_Closed(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_SizeChanged(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_SizeChanged(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_VisibilityChanged(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_VisibilityChanged(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE Activate() = 0;
    virtual HRESULT STDMETHODCALLTYPE Close() = 0;
};

// Windows.UI.Xaml.Media.IVisualTreeHelperStatics
struct IVisualTreeHelperStatics : public IInspectable {
    static constexpr GUID iid = {0xE75758C4, 0xD25D, 0x4B1D, {0x97, 0x1F, 0x59, 0x6F, 0x17, 0xF1, 0x2B, 0xAA}}; // E75758C4-D25D-4B1D-971F-596F17F12BAA
    virtual HRESULT STDMETHODCALLTYPE FindElementsInHostCoordinates(Point intersectingPoint, IInspectable* subtree, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE FindElementsInHostCoordinates_2(Rect intersectingRect, IInspectable* subtree, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE FindElementsInHostCoordinates_3(Point intersectingPoint, IInspectable* subtree, boolean includeAllElements, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE FindElementsInHostCoordinates_4(Rect intersectingRect, IInspectable* subtree, boolean includeAllElements, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetChild(IInspectable* reference, INT32 childIndex, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetChildrenCount(IInspectable* reference, INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetParent(IInspectable* reference, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE DisconnectChildrenRecursive(IInspectable* element) = 0;
};

// Windows.UI.Xaml.IFrameworkElement
struct IFrameworkElement : public IInspectable {
    static constexpr GUID iid = {0xA391D09B, 0x4A99, 0x4B7C, {0x9D, 0x8D, 0x6F, 0xA5, 0xD0, 0x1F, 0x6F, 0xBF}}; // A391D09B-4A99-4B7C-9D8D-6FA5D01F6FBF
    virtual HRESULT STDMETHODCALLTYPE get_Triggers(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Resources(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Resources(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Tag(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Tag(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Language(HSTRING* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Language(HSTRING value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_ActualWidth(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_ActualHeight(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Width(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Width(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Height(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Height(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_MinWidth(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_MinWidth(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_MaxWidth(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_MaxWidth(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_MinHeight(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_MinHeight(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_MaxHeight(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_MaxHeight(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_HorizontalAlignment(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_HorizontalAlignment(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_VerticalAlignment(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_VerticalAlignment(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Margin(Thickness* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Margin(Thickness value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Name(HSTRING* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Name(HSTRING value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_BaseUri(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_DataContext(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_DataContext(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Style(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Style(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Parent(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_FlowDirection(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_FlowDirection(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_Loaded(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_Loaded(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_Unloaded(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_Unloaded(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_SizeChanged(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_SizeChanged(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_LayoutUpdated(IInspectable* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_LayoutUpdated(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE FindName(HSTRING name, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetBinding(IInspectable* dp, IInspectable* binding) = 0;
};

// Windows.UI.Xaml.IUIElement
struct IUIElement : public IInspectable {
    static constexpr GUID iid = {0x676D0BE9, 0xB65C, 0x41C6, {0xBA, 0x40, 0x58, 0xCF, 0x87, 0xF2, 0x01, 0xC1}}; // 676D0BE9-B65C-41C6-BA40-58CF87F201C1
    virtual HRESULT STDMETHODCALLTYPE get_DesiredSize(Size* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_AllowDrop(boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_AllowDrop(boolean value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Opacity(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Opacity(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Clip(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Clip(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_RenderTransform(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_RenderTransform(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Projection(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Projection(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_RenderTransformOrigin(Point* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_RenderTransformOrigin(Point value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_IsHitTestVisible(boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_IsHitTestVisible(boolean value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Visibility(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Visibility(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_RenderSize(Size* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_UseLayoutRounding(boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_UseLayoutRounding(boolean value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Transitions(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Transitions(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_CacheMode(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_CacheMode(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_IsTapEnabled(boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_IsTapEnabled(boolean value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_IsDoubleTapEnabled(boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_IsDoubleTapEnabled(boolean value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_IsRightTapEnabled(boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_IsRightTapEnabled(boolean value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_IsHoldingEnabled(boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_IsHoldingEnabled(boolean value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_ManipulationMode(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_ManipulationMode(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_PointerCaptures(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_KeyUp(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_KeyUp(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_KeyDown(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_KeyDown(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_GotFocus(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_GotFocus(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_LostFocus(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_LostFocus(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_DragEnter(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_DragEnter(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_DragLeave(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_DragLeave(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_DragOver(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_DragOver(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_Drop(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_Drop(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_PointerPressed(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_PointerPressed(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_PointerMoved(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_PointerMoved(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_PointerReleased(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_PointerReleased(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_PointerEntered(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_PointerEntered(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_PointerExited(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_PointerExited(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_PointerCaptureLost(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_PointerCaptureLost(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_PointerCanceled(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_PointerCanceled(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_PointerWheelChanged(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_PointerWheelChanged(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_Tapped(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_Tapped(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_DoubleTapped(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_DoubleTapped(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_Holding(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_Holding(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_RightTapped(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_RightTapped(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_ManipulationStarting(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_ManipulationStarting(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_ManipulationInertiaStarting(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_ManipulationInertiaStarting(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_ManipulationStarted(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_ManipulationStarted(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_ManipulationDelta(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_ManipulationDelta(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_ManipulationCompleted(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_ManipulationCompleted(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE Measure(Size availableSize) = 0;
    virtual HRESULT STDMETHODCALLTYPE Arrange(Rect finalRect) = 0;
    virtual HRESULT STDMETHODCALLTYPE CapturePointer(IInspectable* value, boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE ReleasePointerCapture(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE ReleasePointerCaptures() = 0;
    virtual HRESULT STDMETHODCALLTYPE AddHandler(IInspectable* routedEvent, IInspectable* handler, boolean handledEventsToo) = 0;
    virtual HRESULT STDMETHODCALLTYPE RemoveHandler(IInspectable* routedEvent, IInspectable* handler) = 0;
    virtual HRESULT STDMETHODCALLTYPE TransformToVisual(IInspectable* visual, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE InvalidateMeasure() = 0;
    virtual HRESULT STDMETHODCALLTYPE InvalidateArrange() = 0;
    virtual HRESULT STDMETHODCALLTYPE UpdateLayout() = 0;
};

// Windows.UI.Xaml.Controls.ITextBlock
struct ITextBlock : public IInspectable {
    static constexpr GUID iid = {0xAE2D9271, 0x3B4A, 0x45FC, {0x84, 0x68, 0xF7, 0x94, 0x95, 0x48, 0xF4, 0xD5}}; // AE2D9271-3B4A-45FC-8468-F7949548F4D5
    virtual HRESULT STDMETHODCALLTYPE get_FontSize(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_FontSize(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_FontFamily(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_FontFamily(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_FontWeight(FontWeight* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_FontWeight(FontWeight value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_FontStyle(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_FontStyle(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_FontStretch(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_FontStretch(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_CharacterSpacing(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_CharacterSpacing(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Foreground(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Foreground(IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_TextWrapping(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_TextWrapping(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_TextTrimming(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_TextTrimming(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_TextAlignment(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_TextAlignment(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Text(HSTRING* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Text(HSTRING value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Inlines(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Padding(Thickness* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Padding(Thickness value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_LineHeight(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_LineHeight(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_LineStackingStrategy(INT32* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_LineStackingStrategy(INT32 value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_IsTextSelectionEnabled(boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_IsTextSelectionEnabled(boolean value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_SelectedText(HSTRING* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_ContentStart(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_ContentEnd(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_SelectionStart(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_SelectionEnd(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_BaselineOffset(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_SelectionChanged(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_SelectionChanged(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE add_ContextMenuOpening(IUnknown* handler, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE remove_ContextMenuOpening(IInspectable* token) = 0;
    virtual HRESULT STDMETHODCALLTYPE SelectAll() = 0;
    virtual HRESULT STDMETHODCALLTYPE Select(IInspectable* start, IInspectable* end) = 0;
    virtual HRESULT STDMETHODCALLTYPE Focus(INT32 value, boolean* result) = 0;
};

// Windows.UI.Xaml.Media.ITranslateTransform
struct ITranslateTransform : public IInspectable {
    static constexpr GUID iid = {0xC975905C, 0x3C36, 0x4229, {0x81, 0x7B, 0x17, 0x8F, 0x64, 0xC0, 0xE1, 0x13}}; // C975905C-3C36-4229-817B-178F64C0E113
    virtual HRESULT STDMETHODCALLTYPE get_X(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_X(DOUBLE value) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Y(DOUBLE* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE put_Y(DOUBLE value) = 0;
};

// Windows.UI.Xaml.Media.IGeneralTransform
struct IGeneralTransform : public IInspectable {
    static constexpr GUID iid = {0xA06798B7, 0xA2EC, 0x415F, {0xAD, 0xE2, 0xEA, 0xDE, 0x93, 0x33, 0xF2, 0xC7}}; // A06798B7-A2EC-415F-ADE2-EADE9333F2C7
    virtual HRESULT STDMETHODCALLTYPE get_Inverse(IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE TransformPoint(Point point, Point* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE TryTransform(Point inPoint, Point* outPoint, boolean* result) = 0;
    virtual HRESULT STDMETHODCALLTYPE TransformBounds(Rect rect, Rect* result) = 0;
};

// Windows.UI.Xaml.Media.IFontFamilyFactory
struct IFontFamilyFactory : public IInspectable {
    static constexpr GUID iid = {0xD5603377, 0x3DAE, 0x4DCD, {0xAF, 0x09, 0xF9, 0x49, 0x8E, 0x9E, 0xC6, 0x59}}; // D5603377-3DAE-4DCD-AF09-F9498E9EC659
    virtual HRESULT STDMETHODCALLTYPE CreateInstanceWithName(HSTRING familyName, IInspectable* baseInterface, IInspectable** innerInterface, IInspectable** result) = 0;
};

// Windows.UI.Xaml.Media.ITransform
struct ITransform : public IInspectable {
    static constexpr GUID iid = {0x4DF74078, 0xBFD6, 0x4ED1, {0x96, 0x82, 0xD2, 0xFD, 0x8B, 0xF2, 0xFE, 0x6F}}; // 4DF74078-BFD6-4ED1-9682-D2FD8BF2FE6F
};

// Windows.UI.Xaml.IDependencyObject
struct IDependencyObject : public IInspectable {
    static constexpr GUID iid = {0x5C526665, 0xF60E, 0x4912, {0xAF, 0x59, 0x5F, 0xE0, 0x68, 0x0F, 0x08, 0x9D}}; // 5C526665-F60E-4912-AF59-5FE0680F089D
    virtual HRESULT STDMETHODCALLTYPE GetValue(IInspectable* dp, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetValue(IInspectable* dp, IInspectable* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE ClearValue(IInspectable* dp) = 0;
    virtual HRESULT STDMETHODCALLTYPE ReadLocalValue(IInspectable* dp, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetAnimationBaseValue(IInspectable* dp, IInspectable** result) = 0;
    virtual HRESULT STDMETHODCALLTYPE get_Dispatcher(IInspectable** result) = 0;
};
} // namespace xabi
