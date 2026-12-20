using System.Reflection;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows;

// Общие сведения об этой сборке предоставляются следующим набором
// набор атрибутов. Измените значения этих атрибутов, чтобы изменить сведения,
// связанные со сборкой.
[assembly: AssemblyTitle("Simple Winamp")]
[assembly: AssemblyDescription("Аудиоплеер в стиле Winamp на WPF (.NET 11)")]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("Simple Winamp")]
[assembly: AssemblyProduct("Simple Winamp")]
[assembly: AssemblyCopyright("Copyright © 2020–2026")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]

// Установка значения False для параметра ComVisible делает типы в этой сборке невидимыми
// для компонентов COM. Если необходимо обратиться к типу в этой сборке через
// из модели COM, установите атрибут ComVisible для этого типа в значение true.
[assembly: ComVisible(false)]
[assembly: InternalsVisibleTo("Task_4.Tests")]
[assembly: TargetPlatform("Windows10.0.19041.0")]
[assembly: SupportedOSPlatform("windows10.0.19041.0")]

//Чтобы начать создание локализуемых приложений, задайте
//<UICulture>CultureYouAreCodingWith</UICulture> в файле .csproj
//в <PropertyGroup>. Например, при использовании английского (США)
//в своих исходных файлах установите <UICulture> в en-US.  Затем отмените преобразование в комментарий
//атрибута NeutralResourceLanguage ниже.  Обновите "en-US" в
//строка внизу для обеспечения соответствия настройки UICulture в файле проекта.

//[assembly: NeutralResourcesLanguage("en-US", UltimateResourceFallbackLocation.Satellite)]


[assembly: ThemeInfo(
    ResourceDictionaryLocation.None, //где расположены словари ресурсов по конкретным тематикам
                                     //(используется, если ресурс не найден на странице,
                                     // или в словарях ресурсов приложения)
    ResourceDictionaryLocation.SourceAssembly //где расположен словарь универсальных ресурсов
                                              //(используется, если ресурс не найден на странице,
                                              // в приложении или в каких-либо словарях ресурсов для конкретной темы)
)]


// Версионирование сборки по стандарту SemVer 2.0.0 (0.MINOR.PATCH-beta.N):
// - AssemblyVersion:              0.MINOR.0.0   (стабильна в пределах MINOR)
// - AssemblyFileVersion:          0.MINOR.PATCH.N (точный номер бета-сборки для свойств .exe)
// - AssemblyInformationalVersion: 0.MINOR.PATCH-beta.N (отображаемая версия SemVer)
[assembly: AssemblyVersion("0.20.0.0")]
[assembly: AssemblyFileVersion("0.20.0.1")]
[assembly: AssemblyInformationalVersion("0.20.0-beta.1")]
