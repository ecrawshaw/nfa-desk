NFA Desk for Linux (beta)
=========================

NFA Desk is a desktop app for filing ATF eForms Form 1s with the eforms-form1 helper.

This is a beta: the Linux app has had only light testing (Ubuntu 24.04 ARM64) and may have bugs that the Mac
app does not. Please report problems at
https://github.com/ecrawshaw/nfa-desk/issues

Getting started
---------------
1. Unpack the download and open a terminal in the unpacked folder:
       tar -xzf NFA-Desk-Linux-x64-beta.tar.gz
       cd nfa-desk
2. Install it for your user (no sudo needed):
       ./install.sh
   This adds NFA Desk to your applications menu and a `nfa-desk` command.
   You can also run ./nfa-desk straight from this folder without installing.
3. Open NFA Desk. The setup wizard installs what the helper needs (a private Python and Chromium) and walks you
   through your trust, responsible persons and documents.

Chromium needs some system libraries. On Debian or Ubuntu the setup installs them with apt, which asks for your
password through sudo. If setup says Chromium can't start, open a terminal and run:
    cd ~/.local/share/"NFA Desk"/helper
    sudo .venv/bin/python -m playwright install-deps chromium
then click Install again. On other distributions, install Chromium's libraries with your package manager.

Requirements
------------
- 64-bit Linux (x86-64 or ARM64) with a desktop (X11, or Wayland with XWayland).
- glibc 2.27 or later, and the ICU library (libicu), which most desktop distributions already have.
- curl or wget (the setup downloads Python and Chromium).

Where things are
----------------
- App (after ./install.sh):   ~/.local/opt/nfa-desk
- Settings:                   ~/.config/NFA Desk
- Helper, records and logs:   ~/.local/share/NFA Desk
Settings > Open data folder opens the helper folder.

Uninstall
---------
    ~/.local/opt/nfa-desk/install.sh --uninstall
This removes the app but keeps your records in ~/.local/share/NFA Desk.

Safety
------
NFA Desk never asks for, stores or types your eForms login, the emailed code, your PIN or an SSN. You type those
yourself in the browser window the helper opens. Check every field before you submit: you are responsible for what
you file. NFA Desk is not affiliated with ATF and is not legal advice.
