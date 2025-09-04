//! ./launcher_linux/src/main.rs
use nix::sys::signal::{kill, Signal};
use nix::unistd::Pid;
use std::process::{Command, Stdio};
use std::thread;
use std::time::Duration;

fn run_daoc() {
    // --- Configuration ---
    // IMPORTANT: Adjust these paths for your system!
    let wine_executable = "wine";
    let game_path = "/home/user/.wine/drive_c/DAoC/game1127.dll"; // Example path
    let patcher_path = "./target/x86_64-pc-windows-gnu/release/patcher_windows.exe"; // Path to the compiled patcher
    let game_process_name = "game1127.dll";

    // --- Game Arguments ---
    let ip = "127.0.0.1";
    let port = 10300;
    let account = "myaccount";
    let pass = "mypass";
    let args = format!("{} {} 42 {} {}", ip, port, account, pass);

    // 1. Start the game process using Wine
    println!("[Launcher] Starting game: {}", game_path);
    let mut game_process = Command::new(wine_executable)
        .arg(game_path)
        .args(args.split_whitespace())
        .stdout(Stdio::null()) // Suppress game output from the launcher
        .stderr(Stdio::null())
        .spawn()
        .expect("Failed to start game process with Wine.");

    let game_pid = Pid::from_raw(game_process.id() as i32);
    println!("[Launcher] Game started with Linux PID: {}", game_pid);

    // Give the process a moment to initialize before suspending
    thread::sleep(Duration::from_millis(500));

    // 2. Suspend the game process using a Linux signal
    println!("[Launcher] Suspending game process...");
    if let Err(e) = kill(game_pid, Signal::SIGSTOP) {
        eprintln!(
            "[Launcher] Failed to suspend game process: {}. Aborting.",
            e
        );
        game_process.kill().expect("Could not kill game process.");
        return;
    }

    // 3. Run the Windows patcher process via Wine
    println!("[Launcher] Running patcher...");
    let patcher_status = Command::new(wine_executable)
        .arg(patcher_path)
        .arg("--process-name")
        .arg(game_process_name)
        .status() // This waits for the patcher to complete
        .expect("Failed to run patcher with Wine.");

    if !patcher_status.success() {
        eprintln!(
            "[Launcher] Patcher failed with status: {}. Check patcher output.",
            patcher_status
        );
    } else {
        println!("[Launcher] Patcher completed successfully.");
    }

    // 4. Resume the game process
    println!("[Launcher] Resuming game process...");
    if let Err(e) = kill(game_pid, Signal::SIGCONT) {
        eprintln!("[Launcher] Failed to resume game process: {}.", e);
    }

    // 5. Wait for the game to exit
    println!("[Launcher] Game is running. Waiting for it to exit...");
    let final_status = game_process
        .wait()
        .expect("Failed to wait for game process.");
    println!("[Launcher] Game has exited with status: {}", final_status);
}
