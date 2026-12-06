import { basketApi, catalogApi, discountApi } from "./api";
import type { Product, ShoppingCart, ShoppingCartItem } from "./types";

/**
 * Basket.API subtracts the current discount from every item price each time a basket is POSTed.
 * The stored basket already contains discounted prices, so re-posting it unchanged would discount twice.
 * Therefore every save sends the catalog LIST price again.
 */
async function listPrice(item: ShoppingCartItem): Promise<number> {
  try {
    return (await catalogApi.get(item.productId)).price;
  } catch {
    // product removed from the catalog: reconstruct the list price from the stored one
    const coupon = await discountApi.get(item.productName).catch(() => undefined);
    return item.price + (coupon?.amount ?? 0);
  }
}

export async function saveItems(userName: string, items: ShoppingCartItem[]): Promise<ShoppingCart> {
  const priced = await Promise.all(items.map(async (item) => ({ ...item, price: await listPrice(item) })));
  return basketApi.update({ userName, items: priced });
}

export async function addProductToBasket(userName: string, product: Product, quantity = 1, color = "Black") {
  const basket = await basketApi.get(userName);
  const existing = basket.items.find((i) => i.productId === product.id);

  const items = existing
    ? basket.items.map((i) => (i === existing ? { ...i, quantity: i.quantity + quantity } : i))
    : [...basket.items, { productId: product.id, productName: product.name, quantity, color, price: product.price }];

  return saveItems(userName, items);
}
