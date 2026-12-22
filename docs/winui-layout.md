# WinUI layout

The [WinUI Gallery](https://github.com/microsoft/WinUI-Gallery) is the reference for controls and typography. The [settings sample](https://github.com/microsoft/WinUI-Gallery/blob/main/WinUIGallery/Pages/SettingsPage.xaml) provides the card spacing and maximum content width for Settings.

Use the built-in WinUI theme resources for accent colors, selection, focus, validation and disabled states. The shared styles in `Resources/Brand.xaml` leave the Windows accent and contrast settings intact.

| Element | Implementation |
| --- | --- |
| Page | NavigationView, TitleTextBlockStyle and 32 effective pixels of horizontal inset |
| Headings and labels | SectionHeadingStyle wraps subtitle text. BodyStrongTextBlockStyle identifies short labels. DetailCaptionStyle uses secondary text. |
| Cards | CardPanelStyle supplies card fill, stroke, OverlayCornerRadius and 16 pixels of padding. TableHeaderStyle reduces vertical padding to 8. |
| Forms | 12 pixels between fields. The project editor stacks fields for long labels. |
| Icons | WinUI glyphs for navigation and actions. The project illustration uses a larger home glyph. The tree and device views retain specialist icon fonts for KNX objects. |

Below 640 effective pixels of window width the project search moves below the creation button. The structure workspace reserves 880 pixels for the tree, two draggable dividers, device area and properties. Manufacturer and KNX views reserve 640 and 760 pixels respectively. Horizontal scrolling keeps the panes accessible in smaller windows.

For visual verification, use a sample project and check the project list, a selected room with its devices, and the new project dialog. Repeat with light, dark and contrast themes, narrow and wide windows and increased text size. Check keyboard focus, menu dismissal, disabled export, selection, resizing and dialog cancellation.
