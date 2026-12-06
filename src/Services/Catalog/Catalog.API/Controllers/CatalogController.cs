using Catalog.API.Entities;
using Catalog.API.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace Catalog.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class CatalogController(IProductRepository repository, ILogger<CatalogController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<Product>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<Product>>> GetProducts() =>
        Ok(await repository.GetProducts());

    [HttpGet("{id:length(24)}", Name = "GetProduct")]
    [ProducesResponseType(typeof(Product), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<Product>> GetProductById(string id)
    {
        var product = await repository.GetProduct(id);
        if (product is null)
        {
            logger.LogWarning("Product {ProductId} was not found", id);
            return NotFound();
        }

        return Ok(product);
    }

    [HttpGet("[action]/{category}", Name = "GetProductByCategory")]
    [ProducesResponseType(typeof(IEnumerable<Product>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<Product>>> GetProductByCategory(string category) =>
        Ok(await repository.GetProductByCategory(category));

    [HttpGet("[action]/{name}", Name = "GetProductByName")]
    [ProducesResponseType(typeof(IEnumerable<Product>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<Product>>> GetProductByName(string name) =>
        Ok(await repository.GetProductByName(name));

    [HttpPost]
    [ProducesResponseType(typeof(Product), StatusCodes.Status201Created)]
    public async Task<ActionResult<Product>> CreateProduct([FromBody] Product product)
    {
        await repository.CreateProduct(product);
        logger.LogInformation("Product {ProductId} ({ProductName}) created", product.Id, product.Name);

        return CreatedAtRoute("GetProduct", new { id = product.Id }, product);
    }

    [HttpPut]
    [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateProduct([FromBody] Product product)
    {
        var updated = await repository.UpdateProduct(product);
        logger.LogInformation("Product {ProductId} update succeeded: {Updated}", product.Id, updated);

        return Ok(updated);
    }

    [HttpDelete("{id:length(24)}", Name = "DeleteProduct")]
    [ProducesResponseType(typeof(bool), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteProductById(string id)
    {
        var deleted = await repository.DeleteProduct(id);
        logger.LogInformation("Product {ProductId} delete succeeded: {Deleted}", id, deleted);

        return Ok(deleted);
    }
}
