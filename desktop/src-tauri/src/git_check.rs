//! git comes from the system (spec "git missing"): checked once per start, before the sidecar starts.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum InstallHint {
    Apt,
    Dnf,
    Pacman,
    Zypper,
    Generic,
}

impl InstallHint {
    pub fn command(self) -> &'static str {
        match self {
            InstallHint::Apt => "sudo apt install git",
            InstallHint::Dnf => "sudo dnf install git",
            InstallHint::Pacman => "sudo pacman -S git",
            InstallHint::Zypper => "sudo zypper install git",
            InstallHint::Generic => "Install git with your distribution's package manager.",
        }
    }
}

/// From the contents of `/etc/os-release` (`ID`, then `ID_LIKE`).
pub fn install_hint(os_release: &str) -> InstallHint {
    let field = |name: &str| {
        os_release
            .lines()
            .find_map(|line| line.strip_prefix(name)?.strip_prefix('='))
            .map(|v| v.trim().trim_matches('"').to_ascii_lowercase())
            .unwrap_or_default()
    };
    let id = field("ID");
    let like = field("ID_LIKE");
    std::iter::once(id.as_str())
        .chain(like.split_whitespace())
        .find_map(|name| match name {
            "debian" | "ubuntu" => Some(InstallHint::Apt),
            "fedora" | "rhel" | "centos" => Some(InstallHint::Dnf),
            "arch" => Some(InstallHint::Pacman),
            "suse" | "opensuse" => Some(InstallHint::Zypper),
            n if n.starts_with("opensuse") => Some(InstallHint::Zypper),
            _ => None,
        })
        .unwrap_or(InstallHint::Generic)
}

const OS_RELEASE: &str = "/etc/os-release";
const GIT: &str = "git";
const XCODE_SELECT: &str = "/usr/bin/xcode-select";
const TITLE: &str = "TimeOps needs git";
const LATER: &str = "Later";
const DONT_SHOW: &str = "Don't Show Again";
const INSTALL: &str = "Install";
pub const GUIDE: &str = "docs/user-guide/desktop/install.md#git";

/// True when git can run. macOS: the Command Line Tools (`/usr/bin/git` is only a stub without them, and running
/// it would open Apple's installer by itself); Linux: `git --version` on PATH.
pub fn git_available() -> bool {
    let probe = if cfg!(target_os = "macos") {
        std::process::Command::new(XCODE_SELECT).arg("-p").output()
    } else {
        std::process::Command::new(GIT).arg("--version").output()
    };
    probe.map(|o| o.status.success()).unwrap_or(false)
}

/// What the user picked on the notice.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Choice {
    Install,
    Later,
    DontShowAgain,
}

/// Shows the notice (blocking; call off the main thread) and runs Apple's installer when asked.
pub fn notify(app: &tauri::AppHandle) -> Choice {
    use tauri_plugin_dialog::{DialogExt, MessageDialogButtons, MessageDialogResult};
    let mac = cfg!(target_os = "macos");
    let message = if mac {
        "TimeOps uses git to fetch application sources from Git repositories. git comes with Apple's free \
         Command Line Tools: Install opens Apple's installer (a few minutes). TimeOps works meanwhile; \
         deploys from Git need git."
            .to_string()
    } else {
        let hint = install_hint(&std::fs::read_to_string(OS_RELEASE).unwrap_or_default());
        format!(
            "TimeOps uses git to fetch application sources from Git repositories, and git is not installed. \
             Install it from a terminal, then restart TimeOps:\n\n{}\n\nMore: {GUIDE}",
            hint.command()
        )
    };
    let buttons = if mac {
        MessageDialogButtons::YesNoCancelCustom(INSTALL.into(), LATER.into(), DONT_SHOW.into())
    } else {
        MessageDialogButtons::OkCancelCustom(LATER.into(), DONT_SHOW.into())
    };
    let result = app.dialog().message(message).title(TITLE).buttons(buttons).blocking_show_with_result();
    let choice = match result {
        MessageDialogResult::Custom(label) if label == INSTALL => Choice::Install,
        MessageDialogResult::Custom(label) if label == DONT_SHOW => Choice::DontShowAgain,
        MessageDialogResult::Yes if mac => Choice::Install,
        MessageDialogResult::Cancel => Choice::DontShowAgain,
        _ => Choice::Later,
    };
    if choice == Choice::Install {
        let _ = std::process::Command::new(XCODE_SELECT).arg("--install").spawn();
    }
    choice
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn install_hint_by_distribution() {
        let cases = [
            ("ID=ubuntu\nID_LIKE=debian\n", InstallHint::Apt),
            ("ID=debian\n", InstallHint::Apt),
            ("ID=linuxmint\nID_LIKE=\"ubuntu debian\"\n", InstallHint::Apt),
            ("ID=fedora\n", InstallHint::Dnf),
            ("ID=\"rocky\"\nID_LIKE=\"rhel centos fedora\"\n", InstallHint::Dnf),
            ("ID=arch\n", InstallHint::Pacman),
            ("ID=manjaro\nID_LIKE=arch\n", InstallHint::Pacman),
            ("ID=\"opensuse-tumbleweed\"\nID_LIKE=\"opensuse suse\"\n", InstallHint::Zypper),
            ("ID=nixos\n", InstallHint::Generic),
            ("", InstallHint::Generic),
        ];
        for (release, expected) in cases {
            assert_eq!(install_hint(release), expected, "{release}");
        }
    }
}
