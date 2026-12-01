# Third-party notices

Annexsure is released under the MIT licence (see [LICENSE](LICENSE)). The program file,
`Annexsure.exe`, also contains the software listed here, each part under its own licence.
This file travels with every release so that those notices travel with the program.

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

## .NET runtime and libraries

The program carries the .NET 10 runtime, so that nothing has to be installed to run it, together with
`Microsoft.Extensions.Logging.Abstractions` and `System.Security.Cryptography.Pkcs`, which PDFsharp needs.
<https://github.com/dotnet/runtime>

All are published under the MIT licence, on the same terms as set out above, with this notice:

    Copyright (c) .NET Foundation and Contributors

The .NET runtime in turn contains work by others. Its own list is the file `THIRD-PARTY-NOTICES.TXT` in the
repository linked above.

## Windows

The program uses parts of Windows that are already on the computer (to turn a page into a picture, and for
fonts). None of Windows is included in the program file.
