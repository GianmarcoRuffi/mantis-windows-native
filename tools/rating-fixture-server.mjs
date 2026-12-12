// Local-only bridge to the actual 2.0.6 Worker with disposable in-memory SQLite.
import { createServer } from 'node:http'
import { resolve, dirname } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

const root = resolve(dirname(fileURLToPath(import.meta.url)), '../../mantis-clone')
const { fixture } = await import(pathToFileURL(resolve(root, 'rating-service/fixture.mjs')))
const league = fixture()
createServer(async (req, res) => {
  try {
    const chunks = []
    for await (const chunk of req) chunks.push(chunk)
    const response = await league.fetch(new Request('http://127.0.0.1:8787' + req.url, {
      method: req.method,
      headers: req.headers,
      body: chunks.length ? Buffer.concat(chunks) : undefined,
    }))
    res.writeHead(response.status, Object.fromEntries(response.headers))
    res.end(Buffer.from(await response.arrayBuffer()))
  } catch {
    res.writeHead(500)
    res.end('Errore del servizio di collaudo')
  }
}).listen(8787, '127.0.0.1', () => process.stdout.write('Classifica di collaudo locale pronta sulla porta 8787\n'))
