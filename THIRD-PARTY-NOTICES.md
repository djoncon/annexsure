# Third-party notices

Annexsure is released under the MIT licence (see [LICENSE](LICENSE)). The program file,
`Annexsure.exe`, also contains the software listed here, each part under its own licence.
This file travels with every release so that those notices travel with the program.

## What the program file holds

Besides Annexsure's own code, the program file holds these packages, at these versions, and no other. Each
is described under its own heading below.

| Package | Version | What it is |
|---|---|---|
| `PDFsharp` | 6.2.4 | PDFsharp |
| `PDFsharp-MigraDoc` | 6.2.4 | MigraDoc |
| `Microsoft.NETCore.App.Runtime.win-x64` | 10.0 | The .NET runtime's libraries |
| `Microsoft.NETCore.App.Host.win-x64` | 10.0 | The part of the .NET runtime that starts the program |
| `System.Security.Cryptography.Pkcs` | 10.0.15 | A .NET library that PDFsharp and MigraDoc need |
| `Microsoft.Extensions.Logging.Abstractions` | 8.0.3 | A .NET library that PDFsharp and MigraDoc need |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | 8.0.2 | A .NET library that the one above needs |
| `Microsoft.Windows.SDK.NET.Ref` | 10.0.19041.57 | Two libraries for reaching Windows |

The .NET runtime is named without the last part of its version. Each release is built with the fixes to
.NET 10 that are current when it is built, so that last part differs from one release to the next.

The versions of PDFsharp, MigraDoc, `System.Security.Cryptography.Pkcs`, and the Windows package are held in
`src/App/App.csproj`. The two `Microsoft.Extensions` packages are at the versions that PDFsharp 6.2.4 asks
for them at. A step in the build and release workflows reads the built program file and fails if it holds a
package that this table does not name, holds one at another version than the table gives, or does not hold
one that the table names. For the .NET runtime that step asks that it is a finished release of .NET 10.0,
and that its two parts are of one version.

## PDFsharp 6.2.4

Used to read and write PDF files. <https://github.com/empira/PDFsharp>

PDFsharp 6.2.4 is published under the MIT licence. Later versions are not: 6.5.0 is published under the
AGPL, which is why this project stays on 6.2.4.

    Copyright (c) 2001-2026 empira Software GmbH, Troisdorf (Cologne Area), Germany

    Permission is hereby granted, free of charge, to any person obtaining a copy
    of this software and associated documentation files (the "Software"), to deal
    in the Software without restriction, including without limitation the rights
    to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
    copies of the Software, and to permit persons to whom the Software is
    furnished to do so, subject to the following conditions:

    The above copyright notice and this permission notice shall be included in all
    copies or substantial portions of the Software.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
    IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
    FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
    AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
    LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
    OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
    SOFTWARE.

### BigGustave, inside PDFsharp

PDFsharp 6.2.4 reads PNG pictures with a copy of BigGustave, which it carries in its own source under
`PdfSharp/Internal/Png/BigGustave`. BigGustave is released into the public domain under the Unlicense, and
names no copyright holder. Its notice reads:

    This is free and unencumbered software released into the public domain.

    Anyone is free to copy, modify, publish, use, compile, sell, or
    distribute this software, either in source code form or as a compiled
    binary, for any purpose, commercial or non-commercial, and by any
    means.

    In jurisdictions that recognize copyright laws, the author or authors
    of this software dedicate any and all copyright interest in the
    software to the public domain. We make this dedication for the benefit
    of the public at large and to the detriment of our heirs and
    successors. We intend this dedication to be an overt act of
    relinquishment in perpetuity of all present and future rights to this
    software under copyright law.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
    EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
    MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
    IN NO EVENT SHALL THE AUTHORS BE LIABLE FOR ANY CLAIM, DAMAGES OR
    OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE,
    ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR
    OTHER DEALINGS IN THE SOFTWARE.

    For more information, please refer to <http://unlicense.org>

### A colour profile, inside PDFsharp

PDFsharp 6.2.4 carries a colour profile, `sRGB2014.icc`, in its own source under `PdfSharp/Resources`. It is
the International Color Consortium's profile of that name, unaltered. <https://www.color.org/srgbprofiles.xalter>

The profile names its copyright owner in itself:

    Copyright International Color Consortium, 2015

The Consortium gives these terms for the profiles it owns:

    This profile is made available by the International Color Consortium, and may be copied,
    distributed, embedded, made, used, and sold without restriction. Altered versions of this
    profile shall have the original identification and copyright information removed and shall
    not be misrepresented as the original profile.

## MigraDoc 6.2.4

Used to set out the page when an email is turned into a PDF. <https://github.com/empira/PDFsharp>

MigraDoc comes from the makers of PDFsharp, in the package `PDFsharp-MigraDoc`, and is kept in the same
source as PDFsharp under the same licence file. Version 6.2.4 is published under the MIT licence, on the
terms set out above, with the same notice:

    Copyright (c) 2001-2026 empira Software GmbH, Troisdorf (Cologne Area), Germany

It is held at 6.2.4 for the same reason as PDFsharp, and the two must stay at the same version.

The package also brings a library that writes documents in another format, `MigraDoc.RtfRendering`. The
program does not use it, and it is left out of the program file.

## .NET runtime and libraries

The program carries the .NET 10 runtime, so that nothing has to be installed to run it, together with
`Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.DependencyInjection.Abstractions`, and
`System.Security.Cryptography.Pkcs`, which PDFsharp and MigraDoc need.
<https://github.com/dotnet/runtime>

All are published under the MIT licence, on the same terms as set out above, with this notice:

    Copyright (c) .NET Foundation and Contributors

The .NET runtime in turn contains work by others. Its own list is the file `THIRD-PARTY-NOTICES.TXT` in the
repository linked above.

## Windows

The program uses parts of Windows that are already on the computer (to turn a page into a picture, to read a
picture in an email when it is of a kind PDFsharp does not read, and for fonts). To reach them, the program
file contains two libraries from Microsoft. The .NET build adds them to any program that uses Windows
features, and Annexsure uses Windows to turn pages into pictures and to read those pictures.

### WinRT.Runtime.dll

From Microsoft's C#/WinRT project, version 2.2.0. <https://github.com/microsoft/CsWinRT>

It is published under the MIT licence, on the same terms as set out above, with this notice:

    Copyright (c) Microsoft Corporation.

### Microsoft.Windows.SDK.NET.dll

From the package `Microsoft.Windows.SDK.NET.Ref` 10.0.19041.57.
<https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref/10.0.19041.57>

It is Microsoft's, and is provided under the Microsoft Software License Terms for the Windows SDK:
<https://aka.ms/WinSDKLicenseURL>. The package gives this notice:

    © Microsoft Corporation. All rights reserved.
