# Third-Party Notices

Miharu uses the open-source libraries, icons, and fonts listed below under their respective licenses. Test-only dependencies (`Microsoft.NET.Test.Sdk`, `xunit.v3`) are not shipped with the application and are excluded from these runtime notices.

The components listed in Miharu's in-app **Settings → About → Acknowledgments / Third-Party Licenses** dialog correspond directly to the primary libraries and icon set below, alongside bundled font and key Windows runtime transitive dependencies.

## Summary

| Component | Version | License | Source / Project Link |
| :--- | :--- | :--- | :--- |
| Avalonia UI (`Avalonia`, `Avalonia.Desktop`) | `12.2.2` | MIT | https://github.com/AvaloniaUI/Avalonia |
| SkiaSharp (`SkiaSharp`) | `3.119.4` | MIT | https://github.com/mono/SkiaSharp |
| Microsoft.Data.Sqlite (`Microsoft.Data.Sqlite`, `Microsoft.Data.Sqlite.Core`) | `11.0.1` | MIT | https://github.com/dotnet/dotnet |
| CommunityToolkit.Mvvm (`CommunityToolkit.Mvvm`) | `8.4.2` | MIT | https://github.com/CommunityToolkit/dotnet |
| Velopack (`Velopack`) | `1.2.161` | MIT | https://github.com/velopack/velopack |
| SharpCompress (`SharpCompress`) | `0.50.12` | MIT | https://github.com/adamhathcock/sharpcompress |
| PDFium (`bblanchon.PDFium.Win32` / `pdfium-binaries`) | `162.0.8244` | Apache-2.0 / BSD-3-Clause | https://github.com/bblanchon/pdfium-binaries |
| Phosphor Icons (`@phosphor-icons/core`) | `2.1.1` | MIT | https://github.com/phosphor-icons/core |
| Inter Font (official hinted static TTFs, embedded) | `4.1` | SIL OFL 1.1 | https://github.com/rsms/inter |
| ANGLE (`Avalonia.Angle.Windows.Natives`) | `2.1.27548.20260419` | BSD-3-Clause | https://github.com/AvaloniaUI/angle |
| HarfBuzzSharp (`HarfBuzzSharp`) | `8.3.1.3` | MIT | https://github.com/mono/SkiaSharp |
| MicroCom.Runtime (`MicroCom.Runtime`) | `0.11.7` | MIT | https://github.com/kekekeks/MicroCom |
| SQLitePCLRaw (`SQLitePCLRaw.core`, `SQLitePCLRaw.bundle_e_sqlite3`, `SQLitePCLRaw.config.e_sqlite3`, `SQLitePCLRaw.provider.e_sqlite3`) | `3.0.5` | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLite (`SQLite`) | `3.53.4` | Public Domain | https://sqlite.org/copyright.html |

## Optional On-Demand External Tools (Not Bundled)

| Component | License | Source / Project Link | Notes |
| :--- | :--- | :--- | :--- |
| `gallery-dl` (`mikf/gallery-dl`) | GPL-2.0 | https://codeberg.org/mikf/gallery-dl | Never bundled with Miharu. Downloaded on demand directly from official Codeberg Releases into `%LocalAppData%\Miharu\tools\gallery-dl.exe` only when requested by the user. |

---

## License Notices & Texts

### Avalonia UI (`Avalonia`, `Avalonia.Desktop`)

- **Version:** `12.2.2`
- **Project:** https://avaloniaui.net/
- **Repository:** https://github.com/AvaloniaUI/Avalonia
- **Copyright:** Copyright 2013-2026 © The AvaloniaUI Project
- **License:** MIT (`https://licenses.nuget.org/MIT`)

---

### SkiaSharp

- **Version:** `3.119.4`
- **Repository:** https://github.com/mono/SkiaSharp
- **License:** MIT

```text
Copyright (c) 2015-2016 Xamarin, Inc.
Copyright (c) 2017-2018 Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

---

### Microsoft.Data.Sqlite

- **Version:** `11.0.1`
- **Repository:** https://github.com/dotnet/dotnet
- **Copyright:** © Microsoft Corporation. All rights reserved.
- **License:** MIT (`https://licenses.nuget.org/MIT`)

---

### CommunityToolkit.Mvvm

- **Version:** `8.4.2`
- **Repository:** https://github.com/CommunityToolkit/dotnet
- **License:** MIT

```text
Copyright © .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED *AS IS*, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NON-INFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

---

### Velopack

- **Version:** `1.2.161`
- **Repository:** https://github.com/velopack/velopack
- **Copyright:** Copyright © Velopack Ltd. All rights reserved.
- **License:** MIT (`https://licenses.nuget.org/MIT`)

---

### SharpCompress

- **Version:** `0.50.12`
- **Repository:** https://github.com/adamhathcock/sharpcompress
- **Copyright:** Copyright © 2014–2026 Adam Hathcock and contributors
- **License:** MIT (`https://licenses.nuget.org/MIT`)

---

### PDFium (`bblanchon.PDFium.Win32` / `pdfium-binaries`)

- **Version:** `162.0.8244`
- **Binary Packaging Repository:** https://github.com/bblanchon/pdfium-binaries (Apache-2.0)
- **Upstream Project:** https://pdfium.googlesource.com/pdfium/ (BSD-3-Clause / Apache-2.0)
- **License:** Apache-2.0 (`https://www.apache.org/licenses/LICENSE-2.0`) and PDFium BSD-3-Clause

Licensed under the Apache License, Version 2.0 (the "License"); you may not use this component except in compliance with the License. Upstream PDFium source code is copyright The PDFium Authors and licensed under the BSD-3-Clause License.

---

### Phosphor Icons (`@phosphor-icons/core`)

- **Version:** `2.1.1` (SVG path geometry embedded in `src/Miharu.Desktop/DesignSystem/Controls/PhosphorIconData.cs`)
- **Project:** https://phosphoricons.com/
- **Repository:** https://github.com/phosphor-icons/core
- **License:** MIT

```text
MIT License

Copyright (c) 2023 Phosphor Icons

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
```

---

### Inter Font (official hinted static TTFs)

- **Version:** `4.1` (hinted `Inter-Regular.ttf`, `Inter-Medium.ttf`, `Inter-SemiBold.ttf`, `Inter-Bold.ttf` embedded under `src/Miharu.Desktop/Assets/Fonts/`)

- **Repository:** https://github.com/rsms/inter
- **License:** SIL Open Font License, Version 1.1

```text
Copyright (c) 2016 The Inter Project Authors (https://github.com/rsms/inter)

This Font Software is licensed under the SIL Open Font License, Version 1.1.
This license is copied below, and is also available with a FAQ at:
http://scripts.sil.org/OFL

-----------------------------------------------------------
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free
and open framework in which fonts may be shared and improved in
partnership with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other license. The requirement
for fonts to remain under this license does not apply to any document
created using the font software.

PERMISSION AND CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved
Font Name(s) unless explicit written permission is granted by the
corresponding Copyright Holder. This restriction only applies to the
primary font name as presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the
Font Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and shall not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE SOFTWARE.
```

---

### ANGLE (`Avalonia.Angle.Windows.Natives`)

- **Version:** `2.1.27548.20260419`
- **Repository:** https://github.com/AvaloniaUI/angle
- **License:** BSD-3-Clause

```text
// Copyright 2018 The ANGLE Project Authors.
// All rights reserved.
//
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions
// are met:
//
//     Redistributions of source code must retain the above copyright
//     notice, this list of conditions and the following disclaimer.
//
//     Redistributions in binary form must reproduce the above
//     copyright notice, this list of conditions and the following
//     disclaimer in the documentation and/or other materials provided
//     with the distribution.
//
//     Neither the name of TransGaming Inc., Google Inc., 3DLabs Inc.
//     Ltd., nor the names of their contributors may be used to endorse
//     or promote products derived from this software without specific
//     prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
// "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED WARRANTIES,
// INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF
// MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED.
// IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR
// ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
// DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE
// GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
// INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER
// IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR
// OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN
// IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

---

### HarfBuzzSharp

- **Version:** `8.3.1.3`
- **Repository:** https://github.com/mono/SkiaSharp
- **License:** MIT

```text
Copyright (c) 2015-2016 Xamarin, Inc.
Copyright (c) 2017-2018 Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

---

### MicroCom.Runtime

- **Version:** `0.11.7`
- **Repository:** https://github.com/kekekeks/MicroCom
- **Copyright:** Copyright 2021 © Nikita Tsukanov
- **License:** MIT (`https://licenses.nuget.org/MIT`)

---

### SQLitePCLRaw

- **Packages:** `SQLitePCLRaw.core`, `SQLitePCLRaw.bundle_e_sqlite3`, `SQLitePCLRaw.config.e_sqlite3`, `SQLitePCLRaw.provider.e_sqlite3`
- **Version:** `3.0.5`
- **Repository:** https://github.com/ericsink/SQLitePCL.raw
- **Copyright:** Copyright 2014-2026 SourceGear, LLC
- **License:** Apache-2.0 (`https://licenses.nuget.org/Apache-2.0`)

Licensed under the Apache License, Version 2.0 (the "License"); you may not use this component except in compliance with the License. You may obtain a copy of the License at:

- https://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software distributed under the License is distributed on an "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. See the License for the specific language governing permissions and limitations under the License.

---

### SQLite

- **Version:** `3.53.4`
- **Project:** https://sqlite.org/copyright.html
- **License:** Public Domain

```text
SQLite is Public Domain

https://sqlite.org/copyright.html
```

---

## Standard MIT License Text

For components above referencing `https://licenses.nuget.org/MIT`:

```text
Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```
