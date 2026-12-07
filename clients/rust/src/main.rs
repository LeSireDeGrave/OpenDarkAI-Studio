use std::io::{self, BufRead, BufReader, Write};
use std::net::{Ipv4Addr, SocketAddr, TcpStream};
use std::time::Duration;

fn request(method: &str, path: &str, body: &str) -> io::Result<()> {
    let token = std::env::var("ODAI_TOKEN")
        .map_err(|_| io::Error::other("ODAI_TOKEN requis"))?;
    if !(32..=128).contains(&token.len())
        || !token.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
    {
        return Err(io::Error::other("Jeton invalide"));
    }
    let port = match std::env::var("ODAI_PORT") {
        Ok(value) => value.parse::<u16>().map_err(io::Error::other)?,
        Err(_) => 11435,
    };
    if port < 1024 {
        return Err(io::Error::other("Port invalide"));
    }
    let address = SocketAddr::from((Ipv4Addr::LOCALHOST, port));
    let mut stream = TcpStream::connect_timeout(&address, Duration::from_secs(3))?;
    stream.set_read_timeout(Some(Duration::from_secs(310)))?;
    stream.set_write_timeout(Some(Duration::from_secs(10)))?;

    // HTTP/1.0 imposé pour lire le corps jusqu'à fermeture, sans chunked.
    write!(
        stream,
        "{method} /v1/{path} HTTP/1.0\r\nHost: {address}\r\nAuthorization: Bearer {token}\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: {}\r\n\r\n{body}",
        body.len()
    )?;
    let mut response = BufReader::new(stream);
    let mut line = String::new();
    response.read_line(&mut line)?;
    let status: u16 = line.split_whitespace().nth(1).and_then(|code| code.parse().ok())
        .ok_or_else(|| io::Error::other("Statut HTTP invalide"))?;
    let mut ndjson = false;
    loop {
        line.clear();
        if response.read_line(&mut line)? == 0 {
            return Err(io::Error::other("En-têtes HTTP incomplets"));
        }
        if line == "\r\n" {
            break;
        }
        ndjson |= line.to_ascii_lowercase().starts_with("content-type: application/x-ndjson");
    }
    let mut output = io::stdout().lock();
    let mut done = false;
    loop {
        line.clear();
        if response.read_line(&mut line)? == 0 {
            break;
        }
        // Le contrat ODAI commence chaque ligne NDJSON par le champ type.
        done |= line.starts_with("{\"type\":\"done\",");
        output.write_all(line.as_bytes())?;
        output.flush()?;
    }
    if !(200..300).contains(&status) || ndjson && !done {
        return Err(io::Error::other("Requête ODAI en échec"));
    }
    Ok(())
}

fn main() -> io::Result<()> {
    let mut args = std::env::args().skip(1);
    let command = args.next().unwrap_or_else(|| "models".into());
    match command.as_str() {
        "models" | "health" | "resources" => request("GET", &command, ""),
        "chat" => request("POST", "chat", &args.next().ok_or_else(|| {
            io::Error::other("Fournissez un objet JSON conforme à POST /v1/chat")
        })?),
        "embed" => request("POST", "embeddings", &args.next().ok_or_else(|| {
            io::Error::other("Fournissez un objet JSON conforme à POST /v1/embeddings")
        })?),
        _ => Err(io::Error::other("Commandes : models, health, resources, chat JSON, embed JSON")),
    }
}
