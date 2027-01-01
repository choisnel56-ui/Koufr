#!/bin/bash
# Compile Koufr.exe avec le compilateur fourni par Windows, puis lance les tests.
# Usage : bash construire.sh <dossier de travail>
set -e
cd "$(dirname "$0")"
S="$1"; rm -rf "$S/essai"; mkdir -p "$S/essai"
export MSYS2_ARG_CONV_EXCL='/target;/out;/codepage;/main;/nologo;/r;/optimize;/platform;/resource;/win32icon'
CSC=/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe
W=$(cygpath -w "$S")
OPT="/nologo /codepage:65001 /optimize+ /platform:anycpu /resource:koufr.ico,koufr.ico /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll"
"$CSC" $OPT /target:winexe "/out:$W\\Koufr.exe" /win32icon:koufr.ico Coeur.cs DatesChrome.cs Fenetres.cs
"$CSC" $OPT /target:exe /main:Tests "/out:$W\\Tests.exe" Coeur.cs DatesChrome.cs Fenetres.cs 'tests\Tests.cs'
export PYTHONIOENCODING=utf-8
python tests/verif.py preparer "$W\\essai"
"$S/Tests.exe" "$W\\essai"
python tests/verif.py relire "$W\\essai"
